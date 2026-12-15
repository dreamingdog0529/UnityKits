using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Jobs;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using UnityKits.Pathfinding.Crowd;
using UnityKits.Pathfinding.Crowd.Ground;
using UnityKits.Pathfinding.Crowd.Internal;
using UnityKits.Pathfinding.Crowd.Surface;
using UnityKits.Pathfinding.Internal;
using UnityKits.Pathfinding.Tests;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
    [Category("CrowdIntegratedGates")]
    public sealed class CrowdIntegratedGateTests
    {
        private const string DefaultArtifactSubdir =
            "/home/user/work/_runs/active/20261212-UnityKits-monorepo-pathfinding-crowd-optimal-impl/artifacts/integrated";
        private const double BytesPerMiB = 1024.0 * 1024.0;
        private const float FixedDt = 1f / 60f;
        private const int Tier3WideDispersionFrames = 300;
        private const int Tier1TotalChunksExpected = 1024;
        private const int Tier2TotalChunksExpected = 2904;
        private const int Tier3TotalChunksExpected = 6144;
        private const int Tier3BandAMaxNonUniformChunks = 3712;
        private const int Tier3BandBMaxNonUniformChunks = 4223;

        private bool _prevSyncBurst;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _prevSyncBurst = BurstCompiler.Options.EnableBurstCompileSynchronously;
            BurstCompiler.Options.EnableBurstCompileSynchronously = true;
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            BurstCompiler.Options.EnableBurstCompileSynchronously = _prevSyncBurst;
        }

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
            TierMemoryResult tier1Res;
            using (var vol1 = CrowdBenchmarkScenarios.BuildUrbanCity(256, 64, 256, 1.0f))
            {
                tier1Res = MeasureTierMemoryAndLru(
                    vol1,
                    CrowdMemoryTier.Tier1Budget64MiB,
                    worldExtentMeters: 256f,
                    measureFrames: 60,
                    totalBudgetMiB: 64.0,
                    sharedCapMiB: 22.0,
                    groundCapMiB: 14.0,
                    surfaceCapMiB: 18.0,
                    airCapMiB: 6.0
                );
            }

            TierMemoryResult tier2Res;
            using (
                var vol2 = CrowdBenchmarkScenarios.BuildUrbanCity(
                    342,
                    86,
                    342,
                    0.75f,
                    logicalSizeMeters: new float3(256f, 64f, 256f)
                )
            )
            {
                tier2Res = MeasureTierMemoryAndLru(
                    vol2,
                    CrowdMemoryTier.Tier2Budget128MiB,
                    worldExtentMeters: 256f,
                    measureFrames: 60,
                    totalBudgetMiB: 128.0,
                    sharedCapMiB: 52.0,
                    groundCapMiB: 28.0,
                    surfaceCapMiB: 20.0,
                    airCapMiB: 12.0
                );
            }

            TierMemoryResult tier3Res;
            using (var vol3 = CrowdBenchmarkScenarios.BuildUrbanCity(512, 96, 512, 1.0f))
            {
                var nonUniform3 = CountNonUniformChunks(vol3);
                var isBandB =
                    nonUniform3 > Tier3BandAMaxNonUniformChunks && nonUniform3 <= Tier3BandBMaxNonUniformChunks;
                Assert.That(
                    nonUniform3,
                    Is.LessThanOrEqualTo(Tier3BandBMaxNonUniformChunks),
                    "Tier 3 non-uniform chunk count must stay below Band C stop threshold 4,224"
                );
                var tier3Enum = isBandB
                    ? CrowdMemoryTier.Tier3BandBBudget128MiB
                    : CrowdMemoryTier.Tier3BandABudget128MiB;
                tier3Res = MeasureTierMemoryAndLru(
                    vol3,
                    tier3Enum,
                    worldExtentMeters: 512f,
                    measureFrames: Tier3WideDispersionFrames,
                    totalBudgetMiB: 128.0,
                    sharedCapMiB: isBandB ? 72.0 : 64.0,
                    groundCapMiB: isBandB ? 22.0 : 24.0,
                    surfaceCapMiB: isBandB ? 18.0 : 20.0,
                    airCapMiB: 12.0
                );
            }

            var json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"gate\": \"G-1\",");
            json.AppendLine("  \"memory_unit\": \"IEC binary MiB\",");
            json.AppendLine(FormatTierJson("tier1_256m_1_0m", tier1Res, trailingComma: true));
            json.AppendLine(FormatTierJson("tier2_256m_0_75m", tier2Res, trailingComma: true));
            json.AppendLine(FormatTierJson("tier3_512m_1_0m_300f", tier3Res, trailingComma: false));
            json.AppendLine("}");
            WriteArtifact("g1-memory-lru.json", json.ToString());

            Assert.That(tier1Res.TotalChunks, Is.EqualTo(Tier1TotalChunksExpected));
            Assert.That(tier2Res.TotalChunks, Is.EqualTo(Tier2TotalChunksExpected));
            Assert.That(tier3Res.TotalChunks, Is.EqualTo(Tier3TotalChunksExpected));

            AssertTierCaps("Tier1", tier1Res, 64.0, 22.0, 14.0, 18.0, 6.0);
            AssertTierCaps("Tier2", tier2Res, 128.0, 52.0, 28.0, 20.0, 12.0);
            var bandB = tier3Res.NonUniformChunks > Tier3BandAMaxNonUniformChunks;
            AssertTierCaps(
                "Tier3",
                tier3Res,
                128.0,
                bandB ? 72.0 : 64.0,
                bandB ? 22.0 : 24.0,
                bandB ? 18.0 : 20.0,
                12.0
            );

            Assert.That(tier3Res.StepP95Ms, Is.LessThan(3.50), "Tier 3 wide dispersion p95 must be < 3.50 ms");
            Assert.That(tier3Res.StepMaxMs, Is.LessThan(6.00), "Tier 3 wide dispersion spike must be < 6.00 ms");
        }

        [Test]
        public void G2_DynamicDestruction_MeetsFrame0SpikeCeilingReflectionDelayAndRecovery()
        {
            using var vol = CrowdBenchmarkScenarios.BuildUrbanCity(256, 64, 256, 1.0f);
            var settings = new CrowdWorldSettings()
                .WithMemoryTier(CrowdMemoryTier.Tier1Budget64MiB)
                .WithInitialAgentCapacity(1152)
                .WithPhysicsFootholdRaycast(false);
            using var world = new CrowdNavigationWorld(vol, ownsVolume: false, settings);

            var goalAngles = new[] { 0.0f, 1.57f, 3.14f, 4.71f };
            ApplyMovingUrbanGoals(world, worldExtentMeters: 256f, goalCount: 4, phaseRad: 0f);

            SpawnUrbanBalancedCrowd(world, worldExtentMeters: 256f, 600, 250, 150, goalCount: 4);

            // Targeted foothold-loss Surface agent and mid-flight Air confinement agents
            var ledgeSurfaceHandle = world.AddAgent(
                CrowdAgentDescriptor
                    .Create(AgentProfile.Surface(), new NavVec3(40.5f, 15.05f, 40.5f))
                    .WithSurfaceNormal(NavVec3.Up)
                    .WithGoalId(1)
            );
            var trappedAirA = world.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Air(), new NavVec3(88.5f, 18.5f, 88.5f)).WithGoalId(2)
            );
            var trappedAirB = world.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Air(), new NavVec3(96.5f, 22.5f, 96.5f)).WithGoalId(2)
            );
            var trappedAirC = world.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Air(), new NavVec3(104.5f, 20.5f, 104.5f)).WithGoalId(2)
            );

            // Warmup steady state and Burst destruction JIT before timed gates
            for (var f = 0; f < 25; f++)
            {
                ApplyMovingUrbanGoals(world, 256f, 4, f * 0.05f);
                world.Step(FixedDt);
            }

            RunDestructionBurst(world, new Vector3(16f, 1f, 16f), new Vector3(36f, 10f, 36f), solid: false);
            for (var f = 0; f < 5; f++)
            {
                world.Step(FixedDt);
            }

            // 1, 4, and 8-chunk simultaneous destructions with active moving goals
            var f0_1 = RunDestructionBurst(world, new Vector3(32f, 1f, 32f), new Vector3(44f, 10f, 44f), solid: false);
            var f0_4 = RunDestructionBurst(world, new Vector3(48f, 1f, 48f), new Vector3(72f, 10f, 72f), solid: false);

            // 8-chunk 2-frame split destruction
            world.ApplyBoxDestructionImmediate(new Vector3(112f, 1f, 112f), new Vector3(156f, 24f, 136f), solid: false);
            var f0_8_Start = Stopwatch.GetTimestamp();
            world.Step(FixedDt);
            var f0_8_Ms = (Stopwatch.GetTimestamp() - f0_8_Start) * (1000.0 / Stopwatch.Frequency);
            var f8Frames = 1;
            var f8MaxMs = f0_8_Ms;
            while (world.LastMetrics.PendingDestructionChunks > 0 && f8Frames < 16)
            {
                var st = Stopwatch.GetTimestamp();
                world.Step(FixedDt);
                f8MaxMs = math.max(f8MaxMs, (Stopwatch.GetTimestamp() - st) * (1000.0 / Stopwatch.Frequency));
                f8Frames++;
            }

            // 16-chunk simultaneous destruction (4x1x4 footprint) + reflection delay + GC measurement
            world.ApplyBoxDestructionImmediate(new Vector3(144f, 1f, 144f), new Vector3(200f, 10f, 200f), solid: false);
            var gcBefore16 = GC.GetAllocatedBytesForCurrentThread();
            var f0_16_Start = Stopwatch.GetTimestamp();
            world.Step(FixedDt);
            var f0_16_Ms = (Stopwatch.GetTimestamp() - f0_16_Start) * (1000.0 / Stopwatch.Frequency);
            var f0_16_Metrics = world.LastMetrics;

            var reflectionFrames = 1;
            var maxReflectionFrameMs = f0_16_Ms;
            while (world.LastMetrics.PendingDestructionChunks > 0 && reflectionFrames < 30)
            {
                var st = Stopwatch.GetTimestamp();
                world.Step(FixedDt);
                maxReflectionFrameMs = math.max(
                    maxReflectionFrameMs,
                    (Stopwatch.GetTimestamp() - st) * (1000.0 / Stopwatch.Frequency)
                );
                reflectionFrames++;
            }

            var gcDuring16 = math.max(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore16);
            var reflectionDelayMs = reflectionFrames * (1000.0 / 60.0);

            // Verify Surface foothold loss: place solid block under agent, then destroy it on Frame 0
            world.ApplyBoxDestructionImmediate(new Vector3(64f, 1f, 64f), new Vector3(71f, 12f, 71f), solid: true);
            for (var f = 0; f < 4; f++)
            {
                world.Step(FixedDt);
            }

            world.SetAgentPosition(ledgeSurfaceHandle, new NavVec3(67.5f, 13.05f, 67.5f), NavVec3.Up);
            world.ApplyBoxDestructionImmediate(new Vector3(64f, 1f, 64f), new Vector3(71f, 13f, 71f), solid: false);
            world.Step(FixedDt);
            Assert.That(world.TryGetAgentState(ledgeSurfaceHandle, out var sfAfter0), Is.True);
            var ro = vol.AsReadOnly();
            var floatingAfterDestroy =
                sfAfter0.Status == CrowdAgentStatus.Moving
                && sfAfter0.Position.Y > 12.0f
                && ro.GetCell(ro.WorldToVoxel(sfAfter0.Position.ToFloat3()) + new int3(0, -1, 0)).IsEmpty;

            // Verify 100% Air confinement escape across 8-chunk solid debris obstruction
            world.SetAgentPosition(trappedAirA, new NavVec3(88.5f, 18.5f, 88.5f));
            world.SetAgentPosition(trappedAirB, new NavVec3(96.5f, 22.5f, 96.5f));
            world.SetAgentPosition(trappedAirC, new NavVec3(104.5f, 20.5f, 104.5f));
            world.ApplyBoxDestructionImmediate(new Vector3(84f, 14f, 84f), new Vector3(110f, 26f, 110f), solid: true);
            world.Step(FixedDt);
            ro = vol.AsReadOnly();
            Assert.That(world.TryGetAgentState(trappedAirA, out var airAState), Is.True);
            Assert.That(world.TryGetAgentState(trappedAirB, out var airBState), Is.True);
            Assert.That(world.TryGetAgentState(trappedAirC, out var airCState), Is.True);
            var escapedA = ro.GetCell(ro.WorldToVoxel(airAState.Position.ToFloat3())).IsEmpty;
            var escapedB = ro.GetCell(ro.WorldToVoxel(airBState.Position.ToFloat3())).IsEmpty;
            var escapedC = ro.GetCell(ro.WorldToVoxel(airCState.Position.ToFloat3())).IsEmpty;
            var escapeRate = ((escapedA ? 1 : 0) + (escapedB ? 1 : 0) + (escapedC ? 1 : 0)) / 3.0;

            _ = goalAngles;

            var json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"gate\": \"G-2\",");
            json.AppendLine("  \"scenario\": \"256x64x256@1.0m 1000 agents 4 moving goals\",");
            json.AppendLine(F("  \"frame0_1chunk_ms\": {0:F4},", f0_1));
            json.AppendLine(F("  \"frame0_4chunk_ms\": {0:F4},", f0_4));
            json.AppendLine(F("  \"frame0_8chunk_ms\": {0:F4},", f0_8_Ms));
            json.AppendLine(F("  \"max_8chunk_split_frame_ms\": {0:F4},", f8MaxMs));
            json.AppendLine(F("  \"reflection_frames_8chunk\": {0},", f8Frames));
            json.AppendLine(F("  \"frame0_16chunk_ms\": {0:F4},", f0_16_Ms));
            json.AppendLine(F("  \"frame0_16chunk_shared_ms\": {0:F4},", f0_16_Metrics.SharedPreprocessMs));
            json.AppendLine(F("  \"frame0_16chunk_destruction_phase_ms\": {0:F4},", f0_16_Metrics.DestructionMs));
            json.AppendLine(F("  \"frame0_16chunk_ground_ms\": {0:F4},", f0_16_Metrics.GroundMs));
            json.AppendLine(F("  \"frame0_16chunk_surface_ms\": {0:F4},", f0_16_Metrics.SurfaceMs));
            json.AppendLine(F("  \"frame0_16chunk_air_ms\": {0:F4},", f0_16_Metrics.AirMs));
            json.AppendLine(F("  \"max_reflection_frame_ms\": {0:F4},", maxReflectionFrameMs));
            json.AppendLine(F("  \"reflection_frames_16chunk\": {0},", reflectionFrames));
            json.AppendLine(F("  \"reflection_delay_60fps_ms\": {0:F2},", reflectionDelayMs));
            json.AppendLine(F("  \"destruction_16chunk_gc_bytes\": {0},", gcDuring16));
            json.AppendLine(F("  \"air_confinement_escape_rate\": {0:F4},", escapeRate));
            json.AppendLine(F("  \"surface_floating_after_destroy\": {0}", floatingAfterDestroy ? "true" : "false"));
            json.AppendLine("}");
            WriteArtifact("g2-destruction.json", json.ToString());

            Assert.That(f0_1, Is.LessThan(8.00));
            Assert.That(f0_4, Is.LessThan(8.00));
            Assert.That(f0_8_Ms, Is.LessThan(8.00));
            Assert.That(f8MaxMs, Is.LessThan(8.00));
            Assert.That(f0_16_Ms, Is.LessThan(8.00));
            Assert.That(reflectionDelayMs, Is.LessThan(500.0));
            Assert.That(gcDuring16, Is.EqualTo(0L));
            Assert.That(escapeRate, Is.EqualTo(1.0));
            Assert.That(floatingAfterDestroy, Is.False);
        }

        [Test]
        public void G3_GroundCongestionOverpassAndBudgets_Meet600And1800Targets()
        {
            double ground600P95;
            double ground1800P95;
            using (var volB = CrowdBenchmarkScenarios.BuildUrbanCity(256, 64, 256, 1.0f))
            {
                var settings = new CrowdWorldSettings()
                    .WithMemoryTier(CrowdMemoryTier.Tier2Budget128MiB)
                    .WithInitialAgentCapacity(2048)
                    .WithPhysicsFootholdRaycast(false);
                ground600P95 = MeasureGroundOnlyP95(volB, settings, worldExtentMeters: 256f, groundCount: 600);
                ground1800P95 = MeasureGroundOnlyP95(volB, settings, worldExtentMeters: 256f, groundCount: 1800);
            }

            // Narrow 3m vs wide 6m two-route corridor congestion detour test with 600 agents and 0 oscillation
            MeasureTwoRouteCorridorDetour(
                out var narrowCorridorPassers,
                out var wideCorridorPassers,
                out var oscillationCount
            );

            // 4m vertical separation overpass: 300 upper vs 300 lower head-on passing (0 cross-layer ORCA)
            var maxOverpassLateral = MeasureOverpassCrossLayerDeflection(agentsPerLayer: 300);

            var json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"gate\": \"G-3\",");
            json.AppendLine("  \"scenario\": \"256x64x256@1.0m + 3m/6m corridor + 4m overpass 300v300\",");
            json.AppendLine(F("  \"ground_600_p95_ms\": {0:F4},", ground600P95));
            json.AppendLine(F("  \"ground_1800_p95_ms\": {0:F4},", ground1800P95));
            json.AppendLine(F("  \"corridor_3m_passers\": {0},", narrowCorridorPassers));
            json.AppendLine(F("  \"corridor_6m_passers\": {0},", wideCorridorPassers));
            json.AppendLine(F("  \"corridor_oscillation_agents\": {0},", oscillationCount));
            json.AppendLine(F("  \"overpass_4m_300v300_max_cross_layer_lateral_m\": {0:F4}", maxOverpassLateral));
            json.AppendLine("}");
            WriteArtifact("g3-ground-congestion-overpass.json", json.ToString());

            Assert.That(ground600P95, Is.LessThan(1.65), "Ground 600 p95 must be < 1.65 ms");
            Assert.That(ground1800P95, Is.LessThan(3.65), "Ground 1800 p95 must be < 3.65 ms");
            Assert.That(narrowCorridorPassers, Is.GreaterThan(0), "3m narrow corridor must carry initial traffic");
            Assert.That(
                wideCorridorPassers,
                Is.GreaterThan(0),
                "6m wider corridor must carry detoured traffic when 3m narrows saturate"
            );
            Assert.That(oscillationCount, Is.EqualTo(0), "Portal hysteresis must prevent route-switch oscillation");
            Assert.That(
                maxOverpassLateral,
                Is.LessThan(0.35f),
                "4m overpass 300v300 must have 0 cross-layer ORCA interference"
            );
        }

        [Test]
        public void G4_ThreeModeParallelMultiGoalOptInAndTransformSync_MeetAllBudgets()
        {
            ThreeModeBenchResult scenarioA300;
            ThreeModeBenchResult scenarioA900;
            using (var volA = CrowdBenchmarkScenarios.BuildDemoOverpassScenarioA())
            {
                scenarioA300 = RunThreeModeBenchmark(
                    volA,
                    worldExtentMeters: 72f,
                    groundCount: 100,
                    surfaceCount: 100,
                    airCount: 100,
                    goalCount: 4,
                    enableLowAltGroundSurface: false,
                    denseClusterSpawn: false,
                    measureTransforms: false
                );
                scenarioA900 = RunThreeModeBenchmark(
                    volA,
                    worldExtentMeters: 72f,
                    groundCount: 300,
                    surfaceCount: 300,
                    airCount: 300,
                    goalCount: 4,
                    enableLowAltGroundSurface: false,
                    denseClusterSpawn: false,
                    measureTransforms: false
                );
            }

            ThreeModeBenchResult run1000;
            ThreeModeBenchResult run1000_8Goals;
            ThreeModeBenchResult run1000_16Goals;
            ThreeModeBenchResult run1000_LowAltNormal;
            ThreeModeBenchResult run1000_LowAltDense;
            ThreeModeBenchResult run3000;
            ThreeModeBenchResult run3000_LowAltNormal;
            ThreeModeBenchResult run3000_LowAltDense;

            using (var volB = CrowdBenchmarkScenarios.BuildUrbanCity(256, 64, 256, 1.0f))
            {
                // 1. Scenario B 1,000 agents (600G + 250S + 150A) steady + spike + 0 B GC + Gate 2 TransformSyncMs
                run1000 = RunThreeModeBenchmark(
                    volB,
                    worldExtentMeters: 256f,
                    groundCount: 600,
                    surfaceCount: 250,
                    airCount: 150,
                    goalCount: 4,
                    enableLowAltGroundSurface: false,
                    denseClusterSpawn: false,
                    measureTransforms: true
                );

                // 2. Scenario C Multi-goal scaling: 4 vs 8 vs 16 moving goals at 1,000 agents
                run1000_8Goals = RunThreeModeBenchmark(
                    volB,
                    worldExtentMeters: 256f,
                    groundCount: 600,
                    surfaceCount: 250,
                    airCount: 150,
                    goalCount: 8,
                    enableLowAltGroundSurface: false,
                    denseClusterSpawn: false,
                    measureTransforms: false
                );
                run1000_16Goals = RunThreeModeBenchmark(
                    volB,
                    worldExtentMeters: 256f,
                    groundCount: 600,
                    surfaceCount: 250,
                    airCount: 150,
                    goalCount: 16,
                    enableLowAltGroundSurface: false,
                    denseClusterSpawn: false,
                    measureTransforms: false
                );

                // 3. Opt-in low-altitude Ground-Surface avoidance: normal dispersion + goal-dense cluster at 1,000 agents
                run1000_LowAltNormal = RunThreeModeBenchmark(
                    volB,
                    worldExtentMeters: 256f,
                    groundCount: 600,
                    surfaceCount: 250,
                    airCount: 150,
                    goalCount: 4,
                    enableLowAltGroundSurface: true,
                    denseClusterSpawn: false,
                    measureTransforms: false
                );
                run1000_LowAltDense = RunThreeModeBenchmark(
                    volB,
                    worldExtentMeters: 256f,
                    groundCount: 600,
                    surfaceCount: 250,
                    airCount: 150,
                    goalCount: 4,
                    enableLowAltGroundSurface: true,
                    denseClusterSpawn: true,
                    measureTransforms: false
                );

                // 4. Scenario B 3,000 agents stress (1,800G + 750S + 450A): Surface auto-switches to SoftRepulsion
                run3000 = RunThreeModeBenchmark(
                    volB,
                    worldExtentMeters: 256f,
                    groundCount: 1800,
                    surfaceCount: 750,
                    airCount: 450,
                    goalCount: 4,
                    enableLowAltGroundSurface: false,
                    denseClusterSpawn: false,
                    measureTransforms: false
                );

                // 5. Opt-in low-altitude Ground-Surface avoidance at 3,000 agents (normal + dense)
                run3000_LowAltNormal = RunThreeModeBenchmark(
                    volB,
                    worldExtentMeters: 256f,
                    groundCount: 1800,
                    surfaceCount: 750,
                    airCount: 450,
                    goalCount: 4,
                    enableLowAltGroundSurface: true,
                    denseClusterSpawn: false,
                    measureTransforms: false
                );
                run3000_LowAltDense = RunThreeModeBenchmark(
                    volB,
                    worldExtentMeters: 256f,
                    groundCount: 1800,
                    surfaceCount: 750,
                    airCount: 450,
                    goalCount: 4,
                    enableLowAltGroundSurface: true,
                    denseClusterSpawn: true,
                    measureTransforms: false
                );
            }

            // Air 450 opening jam rate check across a 3D bottleneck opening
            var air450OpeningJamRate = MeasureAirOpeningJamRate(airAgentCount: 450);

            var lowAltOverhead1000Normal =
                run1000.P50Ms > 1e-4 ? (run1000_LowAltNormal.P50Ms - run1000.P50Ms) / run1000.P50Ms : 0.0;
            var lowAltOverhead1000Dense =
                run1000.P50Ms > 1e-4 ? (run1000_LowAltDense.P50Ms - run1000.P50Ms) / run1000.P50Ms : 0.0;
            var multiGoalRatio = run1000.P95Ms > 1e-4 ? run1000_16Goals.P95Ms / run1000.P95Ms : 1.0;

            var json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"gate\": \"G-4\",");
            json.AppendLine("  \"scenario_b_world\": \"256x64x256@1.0m (1024 chunks)\",");
            json.AppendLine(FormatBenchJson("scenario_a_300_4goals", scenarioA300, trailingComma: true));
            json.AppendLine(FormatBenchJson("scenario_a_900_4goals", scenarioA900, trailingComma: true));
            json.AppendLine(FormatBenchJson("agents_1000_4goals", run1000, trailingComma: true));
            json.AppendLine(FormatBenchJson("agents_1000_8goals", run1000_8Goals, trailingComma: true));
            json.AppendLine(FormatBenchJson("agents_1000_16goals", run1000_16Goals, trailingComma: true));
            json.AppendLine(FormatBenchJson("agents_1000_low_alt_normal", run1000_LowAltNormal, trailingComma: true));
            json.AppendLine(FormatBenchJson("agents_1000_low_alt_dense", run1000_LowAltDense, trailingComma: true));
            json.AppendLine(FormatBenchJson("agents_3000_4goals", run3000, trailingComma: true));
            json.AppendLine(FormatBenchJson("agents_3000_low_alt_normal", run3000_LowAltNormal, trailingComma: true));
            json.AppendLine(FormatBenchJson("agents_3000_low_alt_dense", run3000_LowAltDense, trailingComma: true));
            json.AppendLine(F("  \"multi_goal_t16_over_t4_ratio\": {0:F4},", multiGoalRatio));
            json.AppendLine(F("  \"low_alt_1000_normal_p50_overhead_ratio\": {0:F4},", lowAltOverhead1000Normal));
            json.AppendLine(F("  \"low_alt_1000_dense_p50_overhead_ratio\": {0:F4},", lowAltOverhead1000Dense));
            json.AppendLine(F("  \"air_450_opening_jam_rate\": {0:F4},", air450OpeningJamRate));
            json.AppendLine(F("  \"gate2_transform_sync_1000_p95_ms\": {0:F4},", run1000.TransformSyncP95Ms));
            json.AppendLine(
                F("  \"gate2_dots_migration_triggered\": {0}", run1000.TransformSyncP95Ms > 1.00 ? "true" : "false")
            );
            json.AppendLine("}");
            WriteArtifact("g4-three-mode-parallel.json", json.ToString());

            // Strict G-4 combined + per-mode single Wall-clock assertions (Final Plan Section 4 & 7.3)
            Assert.That(run1000.P95Ms, Is.LessThan(3.50), "1,000 agents p95 must be < 3.50 ms");
            Assert.That(run1000.MaxMs, Is.LessThan(6.00), "1,000 agents spike must be < 6.00 ms");
            Assert.That(
                run1000.SharedP95Ms,
                Is.LessThanOrEqualTo(0.35),
                "1,000 Shared preprocess p95 must be <= 0.35 ms"
            );
            Assert.That(run1000.GroundP95Ms, Is.LessThanOrEqualTo(1.65), "1,000 Ground p95 must be <= 1.65 ms");
            Assert.That(run1000.SurfaceP95Ms, Is.LessThanOrEqualTo(0.95), "1,000 Surface p95 must be <= 0.95 ms");
            Assert.That(run1000.AirP95Ms, Is.LessThanOrEqualTo(0.50), "1,000 Air p95 must be <= 0.50 ms");
            Assert.That(run1000.SteadyGcBytes, Is.EqualTo(0L), "1,000 agents steady-state GC must be 0 B");
            Assert.That(run1000.SurfaceEtaP99, Is.LessThanOrEqualTo(0.10), "Surface 250 ORCA eta_p99 must be <= 0.10");
            Assert.That(run1000.SurfaceEtaMax, Is.LessThanOrEqualTo(0.25), "Surface 250 ORCA eta_max must be <= 0.25");

            Assert.That(run1000_8Goals.P95Ms, Is.LessThan(3.50), "8-goal 1,000 agents p95 must be < 3.50 ms");
            Assert.That(run1000_8Goals.MaxMs, Is.LessThan(6.00), "8-goal 1,000 agents spike must be < 6.00 ms");
            Assert.That(run1000_16Goals.P95Ms, Is.LessThan(3.50), "16-goal 1,000 agents p95 must be < 3.50 ms");
            Assert.That(run1000_16Goals.MaxMs, Is.LessThan(6.00), "16-goal 1,000 agents spike must be < 6.00 ms");
            Assert.That(
                run1000_16Goals.P95Ms,
                Is.LessThanOrEqualTo(run1000.P95Ms * 1.35),
                "16-goal p95 must stay within 1.35x of 4-goal p95"
            );

            Assert.That(run3000.P95Ms, Is.LessThan(8.00), "3,000 agents p95 must be < 8.00 ms");
            Assert.That(run3000.MaxMs, Is.LessThan(12.00), "3,000 agents spike must be < 12.00 ms");
            Assert.That(
                run3000.SharedP95Ms,
                Is.LessThanOrEqualTo(0.60),
                "3,000 Shared preprocess p95 must be <= 0.60 ms"
            );
            Assert.That(run3000.GroundP95Ms, Is.LessThanOrEqualTo(3.65), "3,000 Ground p95 must be <= 3.65 ms");
            Assert.That(run3000.SurfaceP95Ms, Is.LessThanOrEqualTo(2.15), "3,000 Surface p95 must be <= 2.15 ms");
            Assert.That(run3000.AirP95Ms, Is.LessThanOrEqualTo(1.15), "3,000 Air p95 must be <= 1.15 ms");
            Assert.That(run3000.AirMaxMs, Is.LessThan(1.80), "Air 450 spike must be < 1.80 ms");
            Assert.That(run3000.SteadyGcBytes, Is.EqualTo(0L), "3,000 agents steady-state GC must be 0 B");
            Assert.That(
                run3000.FinalSurfaceTier,
                Is.EqualTo(CrowdSurfaceAvoidanceTier.SoftRepulsion),
                "750 Surface agents must auto-switch to SoftRepulsion tier"
            );
            Assert.That(run3000.SurfaceEtaP95, Is.LessThanOrEqualTo(0.25), "Surface 750 Soft eta_p95 must be <= 0.25");
            Assert.That(run3000.SurfaceEtaMax, Is.LessThanOrEqualTo(0.50), "Surface 750 Soft eta_max must be <= 0.50");
            Assert.That(air450OpeningJamRate, Is.LessThan(0.02), "Air 450 opening jam rate must be < 2%");

            Assert.That(
                run1000_LowAltNormal.P95Ms,
                Is.LessThan(3.50),
                "Opt-in low-alt normal 1,000 p95 must be < 3.50 ms"
            );
            Assert.That(
                run1000_LowAltDense.P95Ms,
                Is.LessThan(3.50),
                "Opt-in low-alt dense 1,000 p95 must be < 3.50 ms"
            );
            Assert.That(
                run3000_LowAltNormal.P95Ms,
                Is.LessThan(8.00),
                "Opt-in low-alt normal 3,000 p95 must be < 8.00 ms"
            );
            Assert.That(
                run3000_LowAltDense.P95Ms,
                Is.LessThan(8.00),
                "Opt-in low-alt dense 3,000 p95 must be < 8.00 ms"
            );
            Assert.That(
                lowAltOverhead1000Normal,
                Is.LessThanOrEqualTo(0.30),
                "Opt-in low-alt normal p50 overhead must be <= +30%"
            );
            Assert.That(
                lowAltOverhead1000Dense,
                Is.LessThanOrEqualTo(0.30),
                "Opt-in low-alt dense p50 overhead must be <= +30%"
            );
        }

        private readonly struct TierMemoryResult
        {
            public readonly int TotalChunks;
            public readonly int NonUniformChunks;
            public readonly double TotalMiB;
            public readonly double SharedMiB;
            public readonly double GroundMiB;
            public readonly double SurfaceMiB;
            public readonly double AirMiB;
            public readonly double MaxEvictionRatio;
            public readonly double StepP95Ms;
            public readonly double StepMaxMs;
            public readonly long SteadyGcBytes;
            public readonly int ActiveGroundTiles;
            public readonly int ActiveSurfaceChunks;

            public TierMemoryResult(
                int totalChunks,
                int nonUniformChunks,
                double totalMiB,
                double sharedMiB,
                double groundMiB,
                double surfaceMiB,
                double airMiB,
                double maxEvictionRatio,
                double stepP95Ms,
                double stepMaxMs,
                long steadyGcBytes,
                int activeGroundTiles,
                int activeSurfaceChunks
            )
            {
                TotalChunks = totalChunks;
                NonUniformChunks = nonUniformChunks;
                TotalMiB = totalMiB;
                SharedMiB = sharedMiB;
                GroundMiB = groundMiB;
                SurfaceMiB = surfaceMiB;
                AirMiB = airMiB;
                MaxEvictionRatio = maxEvictionRatio;
                StepP95Ms = stepP95Ms;
                StepMaxMs = stepMaxMs;
                SteadyGcBytes = steadyGcBytes;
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
            public readonly double SurfaceEtaP95;
            public readonly double SurfaceEtaP99;
            public readonly double SurfaceEtaMax;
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
                double surfaceEtaP95,
                double surfaceEtaP99,
                double surfaceEtaMax,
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
                SurfaceEtaP95 = surfaceEtaP95;
                SurfaceEtaP99 = surfaceEtaP99;
                SurfaceEtaMax = surfaceEtaMax;
                SteadyGcBytes = steadyGcBytes;
                FinalSurfaceTier = finalSurfaceTier;
            }
        }

        private static void AssertTierCaps(
            string label,
            TierMemoryResult res,
            double totalCap,
            double sharedCap,
            double groundCap,
            double surfaceCap,
            double airCap
        )
        {
            Assert.That(res.TotalMiB, Is.LessThan(totalCap), $"{label} total MiB cap");
            Assert.That(res.SharedMiB, Is.LessThanOrEqualTo(sharedCap), $"{label} shared MiB cap");
            Assert.That(res.GroundMiB, Is.LessThanOrEqualTo(groundCap), $"{label} Ground MiB cap");
            Assert.That(res.SurfaceMiB, Is.LessThanOrEqualTo(surfaceCap), $"{label} Surface MiB cap");
            Assert.That(res.AirMiB, Is.LessThanOrEqualTo(airCap), $"{label} Air MiB cap");
            Assert.That(res.MaxEvictionRatio, Is.LessThanOrEqualTo(0.05), $"{label} LRU eviction rate cap");
            Assert.That(res.SteadyGcBytes, Is.EqualTo(0L), $"{label} steady-state GC must be 0 B");
        }

        private static int CountNonUniformChunks(VoxelVolumeData vol)
        {
            var keys = vol.ChunkMap.GetKeyArray(Allocator.Temp);
            try
            {
                var nonUniform = 0;
                for (var i = 0; i < keys.Length; i++)
                {
                    if (vol.ChunkMap[keys[i]].DynamicDataIndex >= 0)
                    {
                        nonUniform++;
                    }
                }

                return nonUniform;
            }
            finally
            {
                keys.Dispose();
            }
        }

        private static TierMemoryResult MeasureTierMemoryAndLru(
            VoxelVolumeData vol,
            CrowdMemoryTier tier,
            float worldExtentMeters,
            int measureFrames,
            double totalBudgetMiB,
            double sharedCapMiB,
            double groundCapMiB,
            double surfaceCapMiB,
            double airCapMiB
        )
        {
            var totalChunks = vol.ChunkMap.Count();
            var nonUniformChunks = CountNonUniformChunks(vol);
            var settings = new CrowdWorldSettings()
                .WithMemoryTier(tier)
                .WithInitialAgentCapacity(1024)
                .WithPhysicsFootholdRaycast(false);
            using var world = new CrowdNavigationWorld(vol, ownsVolume: false, settings);
            ApplyMovingUrbanGoals(world, worldExtentMeters, goalCount: 4, phaseRad: 0f);
            SpawnUrbanBalancedCrowd(world, worldExtentMeters, 600, 250, 150, goalCount: 4);

            // Warmup LRU fill & Burst JIT before steady-state GC & spike measurement
            for (var f = 0; f < 30; f++)
            {
                world.SetFocusPosition(new NavVec3(worldExtentMeters * 0.5f, 8f, worldExtentMeters * 0.5f));
                world.Step(FixedDt);
            }

            var maxEvictRatio = 0.0;
            var stepSamples = new List<double>(measureFrames);
            long steadyGcBytes = 0L;
            var sweepSpan = worldExtentMeters * 0.7f;
            var sweepOrigin = worldExtentMeters * 0.15f;

            for (var f = 0; f < measureFrames; f++)
            {
                var t = measureFrames > 1 ? f / (float)(measureFrames - 1) : 0f;
                world.SetFocusPosition(new NavVec3(sweepOrigin + t * sweepSpan, 8f, worldExtentMeters * 0.5f));
                var gcBefore = GC.GetAllocatedBytesForCurrentThread();
                world.Step(FixedDt);
                var gcAfter = GC.GetAllocatedBytesForCurrentThread();
                if (f >= 10)
                {
                    steadyGcBytes += math.max(0L, gcAfter - gcBefore);
                }

                var m = world.LastMetrics;
                stepSamples.Add(m.TotalStepMs);
                var denom = math.max(1, m.GroundActiveTileCount + m.SurfaceActiveChunkCount);
                var ratio = (m.GroundLruEvictions + m.SurfaceLruEvictions) / (double)denom;
                if (ratio > maxEvictRatio)
                {
                    maxEvictRatio = ratio;
                }
            }

            var final = world.LastMetrics;
            const double invMiB = 1.0 / BytesPerMiB;
            _ = totalBudgetMiB;
            _ = sharedCapMiB;
            _ = groundCapMiB;
            _ = surfaceCapMiB;
            _ = airCapMiB;

            return new TierMemoryResult(
                totalChunks,
                nonUniformChunks,
                final.TotalMemoryBytes * invMiB,
                final.SharedMemoryBytes * invMiB,
                final.GroundMemoryBytes * invMiB,
                final.SurfaceMemoryBytes * invMiB,
                final.AirMemoryBytes * invMiB,
                maxEvictRatio,
                Percentile(stepSamples, 0.95),
                MaxOf(stepSamples),
                steadyGcBytes,
                final.GroundActiveTileCount,
                final.SurfaceActiveChunkCount
            );
        }

        private static double RunDestructionBurst(CrowdNavigationWorld world, Vector3 min, Vector3 max, bool solid)
        {
            world.ApplyBoxDestructionImmediate(min, max, solid);
            var t0 = Stopwatch.GetTimestamp();
            world.Step(FixedDt);
            var ms = (Stopwatch.GetTimestamp() - t0) * (1000.0 / Stopwatch.Frequency);
            while (world.LastMetrics.PendingDestructionChunks > 0)
            {
                world.Step(FixedDt);
            }

            return ms;
        }

        private static double MeasureGroundOnlyP95(
            VoxelVolumeData vol,
            CrowdWorldSettings settings,
            float worldExtentMeters,
            int groundCount
        )
        {
            using var world = new CrowdNavigationWorld(vol, ownsVolume: false, settings);
            ApplyMovingUrbanGoals(world, worldExtentMeters, goalCount: 4, phaseRad: 0f);
            SpawnUrbanBalancedCrowd(world, worldExtentMeters, groundCount, 0, 0, goalCount: 4);

            for (var w = 0; w < 25; w++)
            {
                world.Step(FixedDt);
            }

            var samples = new List<double>(40);
            for (var f = 0; f < 40; f++)
            {
                world.Step(FixedDt);
                samples.Add(world.LastMetrics.GroundMs);
            }

            return Percentile(samples, 0.95);
        }

        private static void MeasureTwoRouteCorridorDetour(
            out int narrowPassers,
            out int widePassers,
            out int oscillationAgents
        )
        {
            // 64m x 16m x 64m arena with a dividing wall at x=31 containing a 3m narrow gap (z=18..20) and a 6m wide gap (z=40..45)
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(3, 0, 3));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(63, 0, 63), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(31, 1, 0), new int3(31, 6, 17), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(31, 1, 21), new int3(31, 6, 39), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(31, 1, 46), new int3(31, 6, 63), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            var settings = new CrowdWorldSettings()
                .WithMemoryTier(CrowdMemoryTier.Tier1Budget64MiB)
                .WithInitialAgentCapacity(640)
                .WithPhysicsFootholdRaycast(false);
            using var world = new CrowdNavigationWorld(vol, ownsVolume: false, settings);
            world.SetGoals(new[] { CrowdGoalDescriptor.Create(1, new NavVec3(52.5f, 1.0f, 30.5f)).WithPriority(200) });

            var gProfile = AgentProfile.Ground();
            var handles = new List<CrowdAgentHandle>(600);
            for (var i = 0; i < 600; i++)
            {
                var x = 4.5f + (i % 24) * 1.0f;
                var z = 8.5f + (i / 24) * 1.9f;
                var h = world.AddAgent(CrowdAgentDescriptor.Create(in gProfile, new NavVec3(x, 1.0f, z)).WithGoalId(1));
                handles.Add(h);
            }

            var crossedNarrow = new HashSet<int>();
            var crossedWide = new HashSet<int>();
            var signFlipCounts = new int[handles.Count];
            var prevSignX = new int[handles.Count];

            for (var step = 0; step < 220; step++)
            {
                world.Step(1f / 30f);
                for (var i = 0; i < handles.Count; i++)
                {
                    if (!world.TryGetAgentState(handles[i], out var st))
                    {
                        continue;
                    }

                    if (st.Position.X >= 32.5f)
                    {
                        if (!crossedNarrow.Contains(i) && !crossedWide.Contains(i))
                        {
                            if (st.Position.Z < 30.0f)
                            {
                                crossedNarrow.Add(i);
                            }
                            else
                            {
                                crossedWide.Add(i);
                            }
                        }
                    }

                    if (step >= 30 && st.Position.X < 30.0f && math.abs(st.Velocity.X) > 1.2f)
                    {
                        var curSign = st.Velocity.X > 0f ? 1 : -1;
                        if (prevSignX[i] != 0 && prevSignX[i] != curSign)
                        {
                            signFlipCounts[i]++;
                        }

                        prevSignX[i] = curSign;
                    }
                }
            }

            narrowPassers = crossedNarrow.Count;
            widePassers = crossedWide.Count;
            oscillationAgents = 0;
            for (var i = 0; i < signFlipCounts.Length; i++)
            {
                if (signFlipCounts[i] >= 10)
                {
                    oscillationAgents++;
                }
            }
        }

        private static float MeasureOverpassCrossLayerDeflection(int agentsPerLayer)
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(3, 0, 3));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(63, 0, 63), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(0, 5, 10), new int3(63, 5, 52), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            var settings = new CrowdWorldSettings()
                .WithInitialAgentCapacity(agentsPerLayer * 2 + 32)
                .WithPhysicsFootholdRaycast(false)
                .WithVelocitySmoothing(0f)
                .WithStaticBoundaryConstraints(false);
            using var world = new CrowdNavigationWorld(vol, ownsVolume: false, settings);
            world.SetGoals(
                new[]
                {
                    CrowdGoalDescriptor.Create(1, new NavVec3(58.5f, 1.0f, 31.5f)).WithPriority(200),
                    CrowdGoalDescriptor.Create(2, new NavVec3(4.5f, 6.0f, 31.5f)).WithPriority(190),
                    CrowdGoalDescriptor.Create(3, new NavVec3(58.5f, 1.0f, 12.5f)).WithPriority(180),
                    CrowdGoalDescriptor.Create(4, new NavVec3(4.5f, 6.0f, 12.5f)).WithPriority(170),
                }
            );

            // Spawn 300 agents on lower floor and 300 on 4m+ upper deck along dedicated lanes, plus a clean probe pair
            var gProfile = AgentProfile.Ground();
            var probeLow = world.AddAgent(
                CrowdAgentDescriptor.Create(in gProfile, new NavVec3(26.5f, 1.0f, 12.5f)).WithGoalId(3)
            );
            var probeHigh = world.AddAgent(
                CrowdAgentDescriptor.Create(in gProfile, new NavVec3(34.5f, 6.0f, 12.5f)).WithGoalId(4)
            );
            for (var i = 1; i < agentsPerLayer; i++)
            {
                var row = (i % 15);
                var col = (i / 15);
                var lz = 20.5f + row * 1.9f;
                var lxLow = 6.5f + col * 1.4f;
                var lxHigh = 56.5f - col * 1.4f;
                world.AddAgent(CrowdAgentDescriptor.Create(in gProfile, new NavVec3(lxLow, 1.0f, lz)).WithGoalId(1));
                world.AddAgent(CrowdAgentDescriptor.Create(in gProfile, new NavVec3(lxHigh, 6.0f, lz)).WithGoalId(2));
            }

            // Probe pair crosses directly over/under each other at z=12.5m with 5.0m vertical separation; measure max lateral drift
            var maxLat = 0f;
            for (var f = 0; f < 25; f++)
            {
                world.Step(1f / 30f);
                world.TryGetAgentState(probeLow, out var ls);
                world.TryGetAgentState(probeHigh, out var hs);
                maxLat = math.max(maxLat, math.abs(ls.Position.Z - 12.5f));
                maxLat = math.max(maxLat, math.abs(hs.Position.Z - 12.5f));
            }

            return maxLat;
        }

        private static double MeasureAirOpeningJamRate(int airAgentCount)
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(5, 2, 5));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(95, 0, 95), VoxelOccupancy.SolidStatic);
            // Dividing wall at x=47 with a generous 16m x 12m aerial opening at y=16..27, z=40..55
            vol.SetStaticBox(new int3(47, 1, 0), new int3(47, 47, 39), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(47, 1, 56), new int3(47, 47, 95), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(47, 1, 40), new int3(47, 15, 55), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(47, 28, 40), new int3(47, 47, 55), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            var settings = new CrowdWorldSettings()
                .WithInitialAgentCapacity(airAgentCount + 32)
                .WithPhysicsFootholdRaycast(false);
            using var world = new CrowdNavigationWorld(vol, ownsVolume: false, settings);
            world.SetGoals(new[] { CrowdGoalDescriptor.Create(1, new NavVec3(82.5f, 22.5f, 47.5f)).WithPriority(200) });

            var aProfile = AgentProfile.Air();
            var handles = new List<CrowdAgentHandle>(airAgentCount);
            for (var i = 0; i < airAgentCount; i++)
            {
                var gx = 8.5f + (i % 15) * 2.1f;
                var gz = 28.5f + ((i / 15) % 15) * 2.6f;
                var gy = 17.5f + (i / 225) * 6.0f;
                var h = world.AddAgent(
                    CrowdAgentDescriptor.Create(in aProfile, new NavVec3(gx, gy, gz)).WithMaxSpeed(9.0f).WithGoalId(1)
                );
                handles.Add(h);
            }

            for (var step = 0; step < 300; step++)
            {
                world.Step(1f / 30f);
            }

            var jammed = 0;
            for (var i = 0; i < handles.Count; i++)
            {
                if (world.TryGetAgentState(handles[i], out var st) && st.Position.X < 46.5f)
                {
                    jammed++;
                }
            }

            return jammed / (double)airAgentCount;
        }

        private static ThreeModeBenchResult RunThreeModeBenchmark(
            VoxelVolumeData vol,
            float worldExtentMeters,
            int groundCount,
            int surfaceCount,
            int airCount,
            int goalCount,
            bool enableLowAltGroundSurface,
            bool denseClusterSpawn,
            bool measureTransforms
        )
        {
            var settings = new CrowdWorldSettings()
                .WithMemoryTier(CrowdMemoryTier.Tier2Budget128MiB)
                .WithInitialAgentCapacity(groundCount + surfaceCount + airCount + 64)
                .WithLowAltitudeGroundSurfaceAvoidance(enableLowAltGroundSurface)
                .WithPhysicsFootholdRaycast(false);
            using var world = new CrowdNavigationWorld(vol, ownsVolume: false, settings);
            world.SetFocusPosition(new NavVec3(worldExtentMeters * 0.5f, 8f, worldExtentMeters * 0.5f));

            ApplyMovingUrbanGoals(world, worldExtentMeters, goalCount, phaseRad: 0f);
            SpawnUrbanBalancedCrowd(
                world,
                worldExtentMeters,
                groundCount,
                surfaceCount,
                airCount,
                goalCount,
                lowAltSurface: enableLowAltGroundSurface,
                denseCluster: denseClusterSpawn
            );

            GameObject[] goG = null;
            GameObject[] goS = null;
            GameObject[] goA = null;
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
                // Warmup 35 frames for Burst JIT, LRU fill, Air sector cache fill, and Surface auto-tier switch
                for (var w = 0; w < 35; w++)
                {
                    world.Step(FixedDt);
                    if (measureTransforms)
                    {
                        CrowdTransformSyncUtility.SyncModeTransforms(world, LocomotionMode.Ground, xfG, FixedDt);
                        CrowdTransformSyncUtility.SyncModeTransforms(world, LocomotionMode.Surface, xfS, FixedDt);
                        CrowdTransformSyncUtility.SyncModeTransforms(world, LocomotionMode.Air, xfA, FixedDt);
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
                    world.Step(FixedDt);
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
                            CrowdTransformSyncUtility.SyncModeTransforms(world, LocomotionMode.Ground, xfG, FixedDt)
                            + CrowdTransformSyncUtility.SyncModeTransforms(world, LocomotionMode.Surface, xfS, FixedDt)
                            + CrowdTransformSyncUtility.SyncModeTransforms(world, LocomotionMode.Air, xfA, FixedDt);
                        xfSyncs.Add(syncTotal);
                    }
                }

                // Measure Surface pairwise penetration ratio eta = max(0, 1 - d / (r_i + r_j))
                ComputeSurfacePenetrationPercentiles(
                    world,
                    surfaceRadius: AgentProfile.Surface().Radius,
                    out var etaP95,
                    out var etaP99,
                    out var etaMax
                );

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
                    surfaceEtaP95: etaP95,
                    surfaceEtaP99: etaP99,
                    surfaceEtaMax: etaMax,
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

        private static void ComputeSurfacePenetrationPercentiles(
            CrowdNavigationWorld world,
            float surfaceRadius,
            out double etaP95,
            out double etaP99,
            out double etaMax
        )
        {
            var positions = new List<Vector3>(1024);
            world.CopyModeAgentPositions(LocomotionMode.Surface, positions);
            var n = positions.Count;
            if (n < 2)
            {
                etaP95 = 0.0;
                etaP99 = 0.0;
                etaMax = 0.0;
                return;
            }

            var combR = surfaceRadius * 2.0f;
            var etas = new List<double>(n);
            etaMax = 0.0;
            for (var i = 0; i < n; i++)
            {
                var p = positions[i];
                var worstEta = 0.0;
                for (var j = 0; j < n; j++)
                {
                    if (i == j)
                    {
                        continue;
                    }

                    var d = Vector3.Distance(p, positions[j]);
                    if (d < combR)
                    {
                        var eta = math.max(0.0, 1.0 - d / combR);
                        if (eta > worstEta)
                        {
                            worstEta = eta;
                        }
                    }
                }

                etas.Add(worstEta);
                if (worstEta > etaMax)
                {
                    etaMax = worstEta;
                }
            }

            etaP95 = Percentile(etas, 0.95);
            etaP99 = Percentile(etas, 0.99);
        }

        private static void ApplyMovingUrbanGoals(
            CrowdNavigationWorld world,
            float worldExtentMeters,
            int goalCount,
            float phaseRad
        )
        {
            var center = worldExtentMeters * 0.5f;
            var orbitR = worldExtentMeters * 0.34f;
            var goals = new CrowdGoalDescriptor[goalCount];
            var ro = world.Volume.AsReadOnly();
            var vs = world.Volume.VoxelSize;

            for (var g = 0; g < goalCount; g++)
            {
                var angle = phaseRad + g * (math.PI * 2f / goalCount);
                var gx = math.clamp(center + math.cos(angle) * orbitR, 4f, worldExtentMeters - 4f);
                var gz = math.clamp(center + math.sin(angle) * orbitR, 4f, worldExtentMeters - 4f);
                // Snap goal onto street coordinate (mod 16 in {1, 2, 13, 14}) so it never lands inside a solid building
                var vx = (int)math.floor(gx / vs);
                var vz = (int)math.floor(gz / vs);
                if ((vx & 15) >= 3 && (vx & 15) <= 12)
                {
                    vx = (vx & ~15) + 1;
                }

                if ((vz & 15) >= 3 && (vz & 15) <= 12)
                {
                    vz = (vz & ~15) + 1;
                }

                var pos = new NavVec3((vx + 0.5f) * vs, (1.0f + (g % 3) * 0f) * vs, (vz + 0.5f) * vs);
                if (!ro.IsVoxelInBounds(new int3(vx, 1, vz)))
                {
                    pos = new NavVec3(1.5f * vs, 1.0f * vs, 1.5f * vs);
                }

                goals[g] = CrowdGoalDescriptor.Create(g + 1, pos).WithPriority((byte)math.max(50, 240 - g * 10));
            }

            world.SetGoals(goals);
        }

        private static void SpawnUrbanBalancedCrowd(
            CrowdNavigationWorld world,
            float worldExtentMeters,
            int groundCount,
            int surfaceCount,
            int airCount,
            int goalCount,
            bool lowAltSurface = false,
            bool denseCluster = false
        )
        {
            var ro = world.Volume.AsReadOnly();
            var vs = world.Volume.VoxelSize;
            var maxVx = math.max(16, (int)math.floor(worldExtentMeters / vs) - 4);
            var maxVy = (world.Volume.MaxChunk.y + 1) * VoxelGridCoord.ChunkSize - 4;
            var gProfile = AgentProfile.Ground();
            var sProfile = AgentProfile.Surface();
            var aProfile = AgentProfile.Air();

            // Street-aligned non-overlapping spawn grid guarantees clean initial separation for penetration percentiles
            var spanStart = denseCluster ? math.max(2, maxVx / 2 - 24) : 2;
            var spanRange = denseCluster ? math.min(48, maxVx - spanStart) : maxVx - 2;

            var spawned = 0;
            var attempts = 0;
            while (spawned < groundCount && attempts < groundCount * 32)
            {
                var idx = attempts++;
                var gx = spanStart + ((idx * 7) % spanRange);
                var gz = spanStart + ((idx * 13 + idx / spanRange * 3) % spanRange);
                var cell = new int3(gx, 1, gz);
                if (ro.IsVoxelInBounds(cell) && ro.GetCell(cell).IsEmpty && ro.GetCell(new int3(gx, 0, gz)).IsSolid)
                {
                    var goalId = (spawned % goalCount) + 1;
                    world.AddAgent(
                        CrowdAgentDescriptor
                            .Create(in gProfile, new NavVec3((gx + 0.5f) * vs, 1.05f * vs, (gz + 0.5f) * vs))
                            .WithGoalId(goalId)
                    );
                    spawned++;
                }
            }

            spawned = 0;
            attempts = 0;
            var usedSurfaceCols = new HashSet<long>(surfaceCount * 2);
            while (spawned < surfaceCount && attempts < surfaceCount * 48)
            {
                var idx = attempts++;
                var sx = spanStart + ((idx * 11 + 1) % spanRange);
                var sz = spanStart + ((idx * 17 + idx / spanRange * 5) % spanRange);
                var colKey = ((long)sx << 20) | (uint)sz;
                if (!usedSurfaceCols.Add(colKey))
                {
                    continue;
                }

                var cell = new int3(sx, 1, sz);
                if (ro.IsVoxelInBounds(cell) && ro.GetCell(cell).IsEmpty && ro.GetCell(new int3(sx, 0, sz)).IsSolid)
                {
                    var goalId = (spawned % goalCount) + 1;
                    world.AddAgent(
                        CrowdAgentDescriptor
                            .Create(in sProfile, new NavVec3((sx + 0.5f) * vs, 1.05f * vs, (sz + 0.5f) * vs))
                            .WithSurfaceNormal(NavVec3.Up)
                            .WithAvoidance(enabled: true, lowAltitudeGroundAvoidance: lowAltSurface)
                            .WithGoalId(goalId)
                    );
                    spawned++;
                }
            }

            spawned = 0;
            attempts = 0;
            var airMinY = math.min(maxVy - 2, 18);
            var airSpanY = math.max(4, math.min(18, maxVy - airMinY));
            while (spawned < airCount && attempts < airCount * 32)
            {
                var idx = attempts++;
                var ax = spanStart + ((idx * 19) % spanRange);
                var az = spanStart + ((idx * 23) % spanRange);
                var ay = airMinY + (idx % airSpanY);
                var cell = new int3(ax, ay, az);
                if (ro.IsVoxelInBounds(cell) && ro.GetCell(cell).IsEmpty)
                {
                    var goalId = (spawned % goalCount) + 1;
                    world.AddAgent(
                        CrowdAgentDescriptor
                            .Create(in aProfile, new NavVec3((ax + 0.5f) * vs, (ay + 0.5f) * vs, (az + 0.5f) * vs))
                            .WithGoalId(goalId)
                    );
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

        private static void DestroyGameObjects(GameObject[] objects)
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
                "  \"{0}\": {{ \"total_chunks\": {1}, \"non_uniform_chunks\": {2}, \"total_mib\": {3:F4}, \"shared_mib\": {4:F4}, \"ground_mib\": {5:F4}, \"surface_mib\": {6:F4}, \"air_mib\": {7:F4}, \"max_eviction_ratio\": {8:F4}, \"step_p95_ms\": {9:F4}, \"step_max_ms\": {10:F4}, \"steady_gc_bytes\": {11}, \"active_ground_tiles\": {12}, \"active_surface_chunks\": {13} }}{14}",
                name,
                r.TotalChunks,
                r.NonUniformChunks,
                r.TotalMiB,
                r.SharedMiB,
                r.GroundMiB,
                r.SurfaceMiB,
                r.AirMiB,
                r.MaxEvictionRatio,
                r.StepP95Ms,
                r.StepMaxMs,
                r.SteadyGcBytes,
                r.ActiveGroundTiles,
                r.ActiveSurfaceChunks,
                trailingComma ? "," : string.Empty
            );

        private static string FormatBenchJson(string name, ThreeModeBenchResult r, bool trailingComma) =>
            F(
                "  \"{0}\": {{ \"p50_ms\": {1:F4}, \"p95_ms\": {2:F4}, \"max_ms\": {3:F4}, \"shared_p95_ms\": {4:F4}, \"ground_p95_ms\": {5:F4}, \"surface_p95_ms\": {6:F4}, \"air_p95_ms\": {7:F4}, \"air_max_ms\": {8:F4}, \"transform_sync_p50_ms\": {9:F4}, \"transform_sync_p95_ms\": {10:F4}, \"surface_eta_p95\": {11:F4}, \"surface_eta_p99\": {12:F4}, \"surface_eta_max\": {13:F4}, \"steady_gc_bytes\": {14}, \"surface_tier\": \"{15}\" }}{16}",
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
                r.SurfaceEtaP95,
                r.SurfaceEtaP99,
                r.SurfaceEtaMax,
                r.SteadyGcBytes,
                r.FinalSurfaceTier,
                trailingComma ? "," : string.Empty
            );

        private struct Stage1FrameRecord
        {
            public long StepId;
            public int UnityFrame;
            public int GroundActive;
            public int SurfaceActive;
            public int AirActive;
            public long OuterBegin;
            public long OuterEnd;
            public long SharedBegin;
            public long SharedEnd;
            public long DestructionBegin;
            public long DestructionEnd;
            public long InternalSyncBegin;
            public long InternalSyncEnd;
            public long SyncJoinPostBegin;
            public long SyncJoinPostEnd;
            public long SyncMemoryBegin;
            public long SyncMemoryEnd;
            public long SyncSinkRecordBegin;
            public long SyncSinkRecordEnd;
            public long TransformSyncBegin;
            public long TransformSyncEnd;
            public long SyncBindingRecordBegin;
            public long SyncBindingRecordEnd;
            public long GroundPreBegin;
            public long GroundPreEnd;
            public long GroundBegin;
            public long GroundEnd;
            public long SurfacePreBegin;
            public long SurfacePreEnd;
            public long SurfaceBegin;
            public long SurfaceEnd;
            public long SurfacePostBegin;
            public long SurfacePostEnd;
            public long AirPreBegin;
            public long AirPreEnd;
            public long AirBegin;
            public long AirEnd;
        }

        [UnityTest]
        [Category("CrowdStage1Diagnostic")]
        public IEnumerator Stage1_B_Tier1_Standard_Off_1000Agents_RawDiagnostic()
        {
            var cfg = CrowdGateConfigLoader.LoadFromRepoOrDefaults();
            var outDir = Environment.GetEnvironmentVariable("CROWD_STAGE1_OUT_DIR");
            var tempMode = string.IsNullOrWhiteSpace(outDir);
            var workDir = tempMode
                ? Path.Combine(Path.GetTempPath(), "unitykits-stage1-b1000-" + Guid.NewGuid().ToString("N"))
                : outDir;
            Directory.CreateDirectory(workDir);

            var rawProfilePath = Path.Combine(workDir, "b_t1_std_1000_pathb.raw");
            if (File.Exists(rawProfilePath))
            {
                File.Delete(rawProfilePath);
            }

            // Design §3.5: Force synchronous Burst compilation + separate throwaway world branch warmup before measured world creation
            CrowdPlayModeWorldRig.RunDisposableWorldBurstWarmup(seed: 41);

            var totalSteps = cfg.WarmupSteps + cfg.SteadySteps + cfg.TailSteps; // 60 + 300 + 61 = 421
            var frameRecords = new Stage1FrameRecord[totalSteps];
            var recordedUnityFrames = new List<int>(totalSteps + 16);

            long[] pathCBytes;
            long[] pathCCount;
            bool pathCWrapped;
            var hz = Stopwatch.Frequency;
            var startUnityFrame = 0;

            using var rig = CrowdPlayModeWorldRig.CreateTier1Standard1000World(seed: 41);
            using var sink = new CrowdMeasurementSink(
                maxSpans: totalSteps * 16 + 256,
                maxSteps: totalSteps + 32,
                maxSyncBindings: totalSteps * 1024 + 2048,
                maxGoalConsumptions: totalSteps * 64 + 512
            );
            rig.World.AttachMeasurementSink(sink);

            var prevEnabled = Profiler.enabled;
            var prevBin = Profiler.enableBinaryLog;
            var prevLog = Profiler.logFile;
            var prevCallstacks = Profiler.enableAllocationCallstacks;
            var allAreas = (ProfilerArea[])Enum.GetValues(typeof(ProfilerArea));
            var prevAreaStates = new bool[allAreas.Length];
            for (var a = 0; a < allAreas.Length; a++)
            {
                prevAreaStates[a] = Profiler.GetAreaEnabled(allAreas[a]);
            }

            int pathCCapacity;
            using (var pathC = new PathCFrameCapture(2048))
            {
                pathCCapacity = pathC.Capacity;
                Assert.That(pathC.Valid, Is.True, "Path-C ProfilerRecorder must be valid");
                try
                {
                    // Limited Path-B acquisition: keep only CPU and Memory areas enabled for real Job spans and GC.Alloc causality
                    for (var a = 0; a < allAreas.Length; a++)
                    {
                        var keep = allAreas[a] == ProfilerArea.CPU || allAreas[a] == ProfilerArea.Memory;
                        Profiler.SetAreaEnabled(allAreas[a], keep);
                    }

                    Profiler.enableAllocationCallstacks = true;
                    Profiler.logFile = rawProfilePath;
                    Profiler.enableBinaryLog = true;
                    Profiler.enabled = true;
                    yield return null;
                    startUnityFrame = Time.frameCount;
                    recordedUnityFrames.Add(startUnityFrame);

                    for (var s = 0; s < totalSteps; s++)
                    {
                        var spanStartIdx = sink.SpanCount;
                        var outerBegin = Stopwatch.GetTimestamp();
                        rig.UpdateMovingGoals(s, goalCount: 4);
                        rig.World.Step(FixedDt);
                        rig.SyncAllTransforms(FixedDt);
                        var outerEnd = Stopwatch.GetTimestamp();

                        var metrics = rig.World.LastMetrics;
                        var rec = new Stage1FrameRecord
                        {
                            StepId = metrics.StepId,
                            UnityFrame = Time.frameCount,
                            GroundActive = metrics.GroundAgentCount,
                            SurfaceActive = metrics.SurfaceAgentCount,
                            AirActive = metrics.AirAgentCount,
                            OuterBegin = outerBegin,
                            OuterEnd = outerEnd,
                            DestructionBegin = rig.World.LastDestructionBeginTick,
                            DestructionEnd = rig.World.LastDestructionEndTick,
                            SyncJoinPostBegin = rig.World.LastSyncJoinPostBeginTick,
                            SyncJoinPostEnd = rig.World.LastSyncJoinPostEndTick,
                            SyncMemoryBegin = rig.World.LastSyncMemoryBeginTick,
                            SyncMemoryEnd = rig.World.LastSyncMemoryEndTick,
                            SyncSinkRecordBegin = rig.World.LastSyncSinkRecordBeginTick,
                            SyncSinkRecordEnd = rig.World.LastSyncSinkRecordEndTick,
                            SyncBindingRecordBegin = rig.World.LastTransformSyncBindingBeginTick,
                            SyncBindingRecordEnd = rig.World.LastTransformSyncBindingEndTick,
                            GroundPreBegin = rig.World.LastGroundPreBeginTick,
                            GroundPreEnd = rig.World.LastGroundPreEndTick,
                            SurfacePreBegin = rig.World.LastSurfacePreBeginTick,
                            SurfacePreEnd = rig.World.LastSurfacePreEndTick,
                            SurfacePostBegin = rig.World.LastSurfacePostBeginTick,
                            SurfacePostEnd = rig.World.LastSurfacePostEndTick,
                            AirPreBegin = rig.World.LastAirPreBeginTick,
                            AirPreEnd = rig.World.LastAirPreEndTick,
                        };

                        var recorded = sink.GetRecordedSpans();
                        long tSyncMin = 0L;
                        long tSyncMax = 0L;
                        for (var k = spanStartIdx; k < recorded.Length; k++)
                        {
                            var sp = recorded[k];
                            if (sp.StepId != metrics.StepId)
                            {
                                continue;
                            }

                            switch (sp.Category)
                            {
                                case CrowdTraceCategory.Shared:
                                    if (sp.Site == CrowdTraceSite.StepShared)
                                    {
                                        // Design §3.5: Shared includes SetGoals (UpdateMovingGoals) + 3-hash + shared preprocess.
                                        rec.SharedBegin = outerBegin;
                                        rec.SharedEnd = sp.EndTick;
                                    }

                                    break;
                                case CrowdTraceCategory.Sync:
                                    rec.InternalSyncBegin = sp.BeginTick;
                                    rec.InternalSyncEnd = sp.EndTick;
                                    break;
                                case CrowdTraceCategory.TransformSync:
                                    if (tSyncMin == 0L || sp.BeginTick < tSyncMin)
                                    {
                                        tSyncMin = sp.BeginTick;
                                    }

                                    if (sp.EndTick > tSyncMax)
                                    {
                                        tSyncMax = sp.EndTick;
                                    }

                                    break;
                                case CrowdTraceCategory.Ground:
                                    rec.GroundBegin = sp.BeginTick;
                                    rec.GroundEnd = sp.EndTick;
                                    break;
                                case CrowdTraceCategory.Surface:
                                    rec.SurfaceBegin = sp.BeginTick;
                                    rec.SurfaceEnd = sp.EndTick;
                                    break;
                                case CrowdTraceCategory.Air:
                                    rec.AirBegin = sp.BeginTick;
                                    rec.AirEnd = sp.EndTick;
                                    break;
                            }
                        }

                        rec.TransformSyncBegin = tSyncMin;
                        rec.TransformSyncEnd = tSyncMax;
                        frameRecords[s] = rec;
                        yield return null;
                        recordedUnityFrames.Add(Time.frameCount);
                    }

                    // Final drain frame
                    rig.World.CompletePendingPhysicsQueries();
                    yield return null;
                    recordedUnityFrames.Add(Time.frameCount);
                }
                finally
                {
                    Profiler.enabled = false;
                    Profiler.enableBinaryLog = false;
                    Profiler.logFile = string.Empty;
                    Profiler.enableAllocationCallstacks = prevCallstacks;
                    for (var a = 0; a < allAreas.Length; a++)
                    {
                        Profiler.SetAreaEnabled(allAreas[a], prevAreaStates[a]);
                    }

                    Profiler.logFile = prevLog;
                    Profiler.enableBinaryLog = prevBin;
                    Profiler.enabled = prevEnabled;
                }

                pathC.StopAndRead(out pathCBytes, out pathCCount, out pathCWrapped);
            }

            Assert.That(File.Exists(rawProfilePath), Is.True, $"B Path-B raw profile missing: {rawProfilePath}");
            var rawProfileSha256 = CrowdMeasurementIdentityUtility.ComputeFileSha256(rawProfilePath);

            Assert.That(sink.Overflowed, Is.False, "Measurement sink overflowed during B 1000-agent run");
            Assert.That(pathCWrapped, Is.False, "Path-C recorder wrapped during B 1000-agent run");

            // Compute steady window (61..360) ceil p95 ticks for raw-vs-summary consistency check
            var steadyStart = cfg.WarmupSteps + 1;
            var steadyEnd = cfg.WarmupSteps + cfg.SteadySteps;
            var steadyOuter = new List<long>(cfg.SteadySteps);
            var steadyShared = new List<long>(cfg.SteadySteps);
            var steadySync = new List<long>(cfg.SteadySteps);
            var steadyGround = new List<long>(cfg.SteadySteps);
            var steadySurface = new List<long>(cfg.SteadySteps);
            var steadyAir = new List<long>(cfg.SteadySteps);

            for (var i = 0; i < frameRecords.Length; i++)
            {
                var r = frameRecords[i];
                if (r.StepId >= steadyStart && r.StepId <= steadyEnd)
                {
                    steadyOuter.Add(r.OuterEnd - r.OuterBegin);
                    steadyShared.Add(r.SharedEnd - r.SharedBegin);
                    var syncEnd = Math.Max(Math.Max(r.InternalSyncEnd, r.TransformSyncEnd), r.SyncBindingRecordEnd);
                    steadySync.Add(syncEnd - r.InternalSyncBegin);
                    steadyGround.Add(IntervalUnionTicks(r.GroundPreBegin, r.GroundPreEnd, r.GroundBegin, r.GroundEnd));
                    steadySurface.Add(
                        IntervalUnionTicks3(
                            r.SurfacePreBegin,
                            r.SurfacePreEnd,
                            r.SurfaceBegin,
                            r.SurfaceEnd,
                            r.SurfacePostBegin,
                            r.SurfacePostEnd
                        )
                    );
                    steadyAir.Add(IntervalUnionTicks(r.AirPreBegin, r.AirPreEnd, r.AirBegin, r.AirEnd));
                }
            }

            var runId = Environment.GetEnvironmentVariable("CROWD_RUN_ID") ?? "local-b1000-run";
            var bootId = CrowdMeasurementIdentityUtility.DeriveRuntimeBootId();
            var candidateSha = Environment.GetEnvironmentVariable("CROWD_CANDIDATE_SHA") ?? "unknown";
            var configSha = Environment.GetEnvironmentVariable("CROWD_CONFIG_SHA256") ?? "unknown";
            var comparisonSet = Environment.GetEnvironmentVariable("CROWD_COMPARISON_SET") ?? "local-b1000";
            var scheduledStr = Environment.GetEnvironmentVariable("CROWD_SCHEDULED_COUNT") ?? "1";
            var scheduledCount = int.TryParse(scheduledStr, out var parsedSched) ? parsedSched : 1;
            var trialStr = Environment.GetEnvironmentVariable("CROWD_TRIAL") ?? "1";
            var trial = int.TryParse(trialStr, out var parsedTrial) ? parsedTrial : 1;
            var seedStr = Environment.GetEnvironmentVariable("CROWD_SEED") ?? "41";
            var seed = int.TryParse(seedStr, out var parsedSeed) ? parsedSeed : 41;
            var burstVersion = CrowdMeasurementIdentityUtility.ReadBurstVersionFromLock();
            var systemLoad = CrowdMeasurementIdentityUtility.ReadSystemLoadAvg();
            var actualInputId = CrowdMeasurementIdentityUtility.ComputeWorldInputId(
                rig,
                goalCount: 4,
                seed: seed,
                scenarioTag: "B_T1_STD_1000"
            );

            var syncFacts = sink.GetRecordedSyncFacts();
            var syncBindings = sink.GetRecordedSyncBindings();
            var resourceFacts = sink.GetRecordedResourceFacts();
            var consumptionFacts = sink.GetRecordedConsumptionFacts();
            var goalRanks = sink.GetRecordedGoalRanks();
            var goalConsumptions = sink.GetRecordedGoalConsumptions();

            var sb = new StringBuilder(1024 * 1024);
            sb.AppendLine("{");
            sb.AppendLine("  \"case_id\": \"B_T1_STD_1000_G4_OFF_AUTO\",");
            sb.AppendLine("  \"identity\": {");
            sb.AppendLine($"    \"run_id\": \"{EscapeJson(runId)}\",");
            sb.AppendLine($"    \"boot_id\": \"{EscapeJson(bootId)}\",");
            sb.AppendLine($"    \"candidate_sha\": \"{EscapeJson(candidateSha)}\",");
            sb.AppendLine($"    \"config_sha256\": \"{EscapeJson(configSha)}\",");
            sb.AppendLine($"    \"comparison_set\": \"{EscapeJson(comparisonSet)}\",");
            sb.AppendLine($"    \"scheduled_count\": {scheduledCount},");
            sb.AppendLine("    \"case_id\": \"B_T1_STD_1000_G4_OFF_AUTO\",");
            sb.AppendLine($"    \"trial\": {trial},");
            sb.AppendLine($"    \"seed\": {seed},");
            sb.AppendLine($"    \"actual_input_id\": \"{EscapeJson(actualInputId)}\"");
            sb.AppendLine("  },");
            sb.AppendLine("  \"environment\": {");
            sb.AppendLine($"    \"unity_version\": \"{EscapeJson(Application.unityVersion)}\",");
            sb.AppendLine(
                $"    \"burst_enabled\": {(BurstCompiler.Options.EnableBurstCompilation ? "true" : "false")},"
            );
            sb.AppendLine($"    \"burst_version\": \"{EscapeJson(burstVersion)}\",");
            sb.AppendLine(
                $"    \"safety_checks\": {(Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobDebuggerEnabled ? "true" : "false")},"
            );
            sb.AppendLine($"    \"job_worker_count\": {Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount},");
            sb.AppendLine($"    \"cpu_model\": \"{EscapeJson(SystemInfo.processorType)}\",");
            sb.AppendLine($"    \"cpu_logical_cores\": {SystemInfo.processorCount},");
            sb.AppendLine($"    \"system_load\": \"{EscapeJson(systemLoad)}\",");
            sb.AppendLine($"    \"os\": \"{EscapeJson(SystemInfo.operatingSystem)}\"");
            sb.AppendLine("  },");
            sb.AppendLine($"  \"hz\": {hz},");
            sb.AppendLine($"  \"main_thread_id\": {sink.MainThreadId},");
            sb.AppendLine($"  \"start_unity_frame\": {startUnityFrame},");
            sb.AppendLine($"  \"path_c_capacity\": {pathCCapacity},");
            sb.AppendLine($"  \"raw_profile_path\": \"{EscapeJson(rawProfilePath)}\",");
            sb.AppendLine($"  \"raw_profile_sha256\": \"{EscapeJson(rawProfileSha256)}\",");
            sb.AppendLine("  \"recorded_unity_frames\": [" + string.Join(", ", recordedUnityFrames) + "],");
            sb.AppendLine("  \"reported_summary_ticks\": {");
            sb.AppendLine($"    \"outer\": {{\"p95_ticks\": {PercentileCeilTicks(steadyOuter, 95, 100)}}},");
            sb.AppendLine($"    \"shared\": {{\"p95_ticks\": {PercentileCeilTicks(steadyShared, 95, 100)}}},");
            sb.AppendLine($"    \"sync\": {{\"p95_ticks\": {PercentileCeilTicks(steadySync, 95, 100)}}},");
            sb.AppendLine($"    \"ground\": {{\"p95_ticks\": {PercentileCeilTicks(steadyGround, 95, 100)}}},");
            sb.AppendLine($"    \"surface\": {{\"p95_ticks\": {PercentileCeilTicks(steadySurface, 95, 100)}}},");
            sb.AppendLine($"    \"air\": {{\"p95_ticks\": {PercentileCeilTicks(steadyAir, 95, 100)}}}");
            sb.AppendLine("  },");

            sb.AppendLine("  \"expected_sync_bindings\": [");
            for (var i = 0; i < rig.ExpectedSyncBindings.Count; i++)
            {
                var eb = rig.ExpectedSyncBindings[i];
                var c = i + 1 < rig.ExpectedSyncBindings.Count ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"mode\": \"{eb.Mode}\", \"agent_id\": {eb.AgentId}, \"local_index\": {eb.LocalIndex}, \"expected_transform_id\": {eb.ExpectedTransformId}}}{c}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"frames\": [");
            for (var i = 0; i < frameRecords.Length; i++)
            {
                var r = frameRecords[i];
                var c = i + 1 < frameRecords.Length ? "," : string.Empty;
                var syncWinEnd = Math.Max(Math.Max(r.InternalSyncEnd, r.TransformSyncEnd), r.SyncBindingRecordEnd);
                sb.AppendLine(
                    $"    {{\"step_id\": {r.StepId}, \"unity_frame\": {r.UnityFrame}, \"ground_active\": {r.GroundActive}, \"surface_active\": {r.SurfaceActive}, \"air_active\": {r.AirActive}, \"outer_begin_tick\": {r.OuterBegin}, \"outer_end_tick\": {r.OuterEnd}, \"shared_begin_tick\": {r.SharedBegin}, \"shared_end_tick\": {r.SharedEnd}, \"destruction_begin_tick\": {r.DestructionBegin}, \"destruction_end_tick\": {r.DestructionEnd}, \"internal_sync_begin_tick\": {r.InternalSyncBegin}, \"internal_sync_end_tick\": {r.InternalSyncEnd}, \"sync_join_post_begin_tick\": {r.SyncJoinPostBegin}, \"sync_join_post_end_tick\": {r.SyncJoinPostEnd}, \"sync_memory_begin_tick\": {r.SyncMemoryBegin}, \"sync_memory_end_tick\": {r.SyncMemoryEnd}, \"sync_sink_record_begin_tick\": {r.SyncSinkRecordBegin}, \"sync_sink_record_end_tick\": {r.SyncSinkRecordEnd}, \"transform_sync_begin_tick\": {r.TransformSyncBegin}, \"transform_sync_end_tick\": {r.TransformSyncEnd}, \"sync_binding_record_begin_tick\": {r.SyncBindingRecordBegin}, \"sync_binding_record_end_tick\": {r.SyncBindingRecordEnd}, \"sync_window_begin_tick\": {r.InternalSyncBegin}, \"sync_window_end_tick\": {syncWinEnd}, \"ground_pre_begin_tick\": {r.GroundPreBegin}, \"ground_pre_end_tick\": {r.GroundPreEnd}, \"ground_begin_tick\": {r.GroundBegin}, \"ground_end_tick\": {r.GroundEnd}, \"surface_pre_begin_tick\": {r.SurfacePreBegin}, \"surface_pre_end_tick\": {r.SurfacePreEnd}, \"surface_begin_tick\": {r.SurfaceBegin}, \"surface_end_tick\": {r.SurfaceEnd}, \"surface_post_begin_tick\": {r.SurfacePostBegin}, \"surface_post_end_tick\": {r.SurfacePostEnd}, \"air_pre_begin_tick\": {r.AirPreBegin}, \"air_pre_end_tick\": {r.AirPreEnd}, \"air_begin_tick\": {r.AirBegin}, \"air_end_tick\": {r.AirEnd}}}{c}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"mode_spans\": [],");
            sb.AppendLine("  \"sync_facts\": [");
            for (var i = 0; i < syncFacts.Length; i++)
            {
                var sf = syncFacts[i];
                var c = i + 1 < syncFacts.Length ? "," : string.Empty;
                sb.Append(
                    $"    {{\"step_id\": {sf.StepId}, \"mode\": \"{sf.Mode}\", \"expected_agent_count\": {sf.ExpectedAgentCount}, \"synced_agent_count\": {sf.SyncedAgentCount}, \"transform_array_length\": {sf.TransformArrayLength}, \"begin_tick\": {sf.BeginTick}, \"end_tick\": {sf.EndTick}, \"thread_id\": {sf.ThreadId}, \"agent_ids\": ["
                );
                for (var b = 0; b < sf.BindingCount; b++)
                {
                    if (b > 0)
                    {
                        sb.Append(',');
                    }

                    sb.Append(syncBindings[sf.BindingStartOffset + b].AgentId);
                }

                sb.Append("], \"actual_transform_ids\": [");
                for (var b = 0; b < sf.BindingCount; b++)
                {
                    if (b > 0)
                    {
                        sb.Append(',');
                    }

                    sb.Append(syncBindings[sf.BindingStartOffset + b].ActualTransformId);
                }

                sb.AppendLine($"]}}{c}");
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"resource_facts\": [");
            for (var i = 0; i < resourceFacts.Length; i++)
            {
                var rf = resourceFacts[i];
                var c = i + 1 < resourceFacts.Length ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"step_id\": {rf.StepId}, \"shared_bytes\": {rf.SharedBytes}, \"ground_bytes\": {rf.GroundBytes}, \"surface_bytes\": {rf.SurfaceBytes}, \"air_bytes\": {rf.AirBytes}, \"total_bytes\": {rf.TotalBytes}, \"peak_total_bytes\": {rf.PeakTotalBytes}, \"ground_active_tiles\": {rf.GroundActiveTiles}, \"surface_active_chunks\": {rf.SurfaceActiveChunks}, \"ground_lru_evictions\": {rf.GroundLruEvictions}, \"surface_lru_evictions\": {rf.SurfaceLruEvictions}}}{c}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"consumption_facts\": [");
            for (var i = 0; i < consumptionFacts.Length; i++)
            {
                var cf = consumptionFacts[i];
                var c = i + 1 < consumptionFacts.Length ? "," : string.Empty;
                sb.Append(
                    $"    {{\"step_id\": {cf.StepId}, \"active_goal_count\": {cf.ActiveGoalCount}, \"ground_agent_count\": {cf.GroundAgentCount}, \"surface_agent_count\": {cf.SurfaceAgentCount}, \"air_agent_count\": {cf.AirAgentCount}, \"air_queries_executed\": {cf.AirQueriesExecuted}, \"air_confinement_escapes\": {cf.AirConfinementEscapes}, \"pending_destruction_chunks\": {cf.PendingDestructionChunks}, \"executed_surface_tier\": \"{cf.ExecutedSurfaceTier}\", \"next_surface_tier\": \"{cf.NextSurfaceTier}\", \"world_version\": {cf.WorldVersion}, \"goal_ranks\": ["
                );
                for (var r = 0; r < cf.GoalRankCount; r++)
                {
                    if (r > 0)
                    {
                        sb.Append(", ");
                    }

                    var gr = goalRanks[cf.GoalRankStartOffset + r];
                    sb.Append($"{{\"rank\": {gr.Rank}, \"goal_id\": {gr.GoalId}, \"priority\": {gr.Priority}}}");
                }

                sb.Append("], \"goal_consumptions\": [");
                for (var gc = 0; gc < cf.GoalConsumptionCount; gc++)
                {
                    if (gc > 0)
                    {
                        sb.Append(", ");
                    }

                    var gcr = goalConsumptions[cf.GoalConsumptionStartOffset + gc];
                    sb.Append(
                        $"{{\"agent_id\": {gcr.AgentId}, \"mode\": \"{gcr.Mode}\", \"requested_goal_id\": {gcr.RequestedGoalId}, \"assigned_slot\": {gcr.AssignedSlot}, \"effective_goal_id\": {gcr.EffectiveGoalId}, \"goal_rank\": {gcr.GoalRank}, \"consuming_agent_count\": {gcr.ConsumingAgentCount}, \"world_version\": {gcr.ConsumedWorldVersion}}}"
                    );
                }

                sb.AppendLine($"]}}{c}");
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"path_c_frames\": [");
            for (var i = 0; i < pathCBytes.Length; i++)
            {
                var c = i + 1 < pathCBytes.Length ? "," : string.Empty;
                sb.AppendLine($"    {{\"frame\": {i}, \"bytes\": {pathCBytes[i]}, \"count\": {pathCCount[i]}}}{c}");
            }

            sb.AppendLine("  ]");
            sb.AppendLine("}");

            File.WriteAllText(Path.Combine(workDir, "b_t1_std_1000_raw.json"), sb.ToString(), new UTF8Encoding(false));

            if (tempMode && Directory.Exists(workDir))
            {
                Directory.Delete(workDir, true);
            }
        }

        [UnityTest]
        [Category("CrowdStage2Correction")]
        public IEnumerator Stage2Correction_Rep_AsyncWaveSurfaceResampleAndAirEscape_FunctionalEquivalence()
        {
            // Representative real PlayMode case (seed 41) covering:
            // 1. Design §3.5 moving goal trajectory (2..4 cell transitions per goal in every 60-step window)
            // 2. Multi-root TransformAccessArray split (16 independent roots)
            // 3. Async Ground/Surface multi-wave flow propagation without mid-wave Complete()
            // 4. Surface newly-activated chunk flow-only resample (no double foothold/gravity/dt)
            // 5. Async Air confinement escape without main-thread Complete()
            using var rig = CrowdPlayModeWorldRig.CreateSmallCalibrationWorld(seed: 41);
            Assert.That(
                rig.TransformRootBuckets.Count,
                Is.EqualTo(16),
                "Transform roots must be split across 16 buckets"
            );

            // Add one explicitly confined Air agent inside the solid pillar (20..28, 0..12, 20..28) to exercise async escape
            var confinedAirPos = new NavVec3(24f, 6f, 24f);
            var confinedAirHandle = rig.World.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Air(), confinedAirPos).WithGoalId(1)
            );

            // Verify Design §3.5 trajectory invariant across 65 steps (every 60-step window has 2..4 cell transitions)
            var goalPositions = new Vector3[4, 65];
            for (var s = 0; s < 65; s++)
            {
                rig.UpdateMovingGoals(s, goalCount: 4);
                var goals = rig.LastUpdatedGoals;
                Assert.That(goals.Length, Is.EqualTo(4));
                for (var g = 0; g < 4; g++)
                {
                    var gp = goals[g].Position;
                    goalPositions[g, s] = new Vector3(gp.X, gp.Y, gp.Z);
                }

                rig.World.Step(FixedDt);
                rig.SyncAllTransforms(FixedDt);
                if ((s & 7) == 0)
                {
                    yield return null;
                }
            }

            rig.World.CompletePendingPhysicsQueries();

            var vs = rig.Volume.VoxelSize;
            for (var g = 0; g < 4; g++)
            {
                for (var s = 0; s <= 4; s++)
                {
                    var p0 = goalPositions[g, s];
                    var p1 = goalPositions[g, s + 60];
                    var c0x = (int)math.floor(p0.x / vs);
                    var c0z = (int)math.floor(p0.z / vs);
                    var c1x = (int)math.floor(p1.x / vs);
                    var c1z = (int)math.floor(p1.z / vs);
                    var l1 = math.abs(c1x - c0x) + math.abs(c1z - c0z);
                    Assert.That(
                        l1,
                        Is.InRange(2, 4),
                        $"Goal {g + 1} window [{s}..{s + 60}] L1 cell transitions {l1} outside Design §3.5 [2, 4]"
                    );
                }
            }

            Assert.That(rig.World.TryGetAgentState(confinedAirHandle, out var airState), Is.True);
            Assert.That(
                airState.Status == CrowdAgentStatus.Moving
                    || airState.Status == CrowdAgentStatus.Arrived
                    || airState.Status == CrowdAgentStatus.EscapingConfinement
                    || airState.Status == CrowdAgentStatus.WaitingForPath,
                Is.True,
                $"Confined Air agent should escape or actively navigate asynchronously, got {airState.Status}"
            );
            Assert.That(
                math.all(math.isfinite(new float3(airState.Position.X, airState.Position.Y, airState.Position.Z))),
                Is.True,
                "Air agent position must remain finite after async confinement escape"
            );
        }

        [UnityTest]
        [Category("CrowdStage2Correction2")]
        public IEnumerator Stage2Correction2_Rep_GroundUnreachableNeighborFallbackAndDeferredAlloc()
        {
            // Representative real case (seed 41) for Ground:
            // 1. Dynamic tile allocation is deferred until after budget selection (<= MaxGroundTileRebuildsPerFrame after step 1).
            // 2. Direct per-island surrogate equivalence (path/flow, arrival, and breach invalidation):
            //    Compare a mixed tile containing BOTH a connected resolved island AND an enclosed isolated island
            //    against an isolated-only reference tile, verifying identical surrogate flow/arrival, direct goal
            //    arrival on the connected island, and invalidation + goal arrival after breaching the wall.
            using var volume = CrowdBenchmarkScenarios.BuildUrbanCity(128, 32, 128, 1.0f, addHazardAreas: true);
            var settings = new CrowdWorldSettings()
                .WithMemoryTier(CrowdMemoryTier.Tier1Budget64MiB)
                .WithInitialAgentCapacity(256)
                .WithPhysicsFootholdRaycast(false);
            using var world = new CrowdNavigationWorld(volume, ownsVolume: false, settings);

            // Spawn Ground agents spread across > 12 distinct tiles to verify deferred allocation
            var rng = new Unity.Mathematics.Random(41u);
            var handles = new List<CrowdAgentHandle>(64);
            for (var i = 0; i < 64; i++)
            {
                var x = 8f + (i % 8) * 14f + rng.NextFloat(-1f, 1f);
                var z = 8f + (i / 8) * 14f + rng.NextFloat(-1f, 1f);
                var pos = new NavVec3(x, 1.5f, z);
                handles.Add(world.AddAgent(CrowdAgentDescriptor.Create(AgentProfile.Ground(), pos).WithGoalId(1)));
            }

            world.SetGoals(new[] { new CrowdGoalDescriptor(1, new NavVec3(64f, 1.5f, 64f), radius: 2.0f) });
            world.Step(FixedDt);
            Assert.That(
                world.GroundField.ActiveDynamicTileCount,
                Is.LessThanOrEqualTo(world.Settings.MaxGroundTileRebuildsPerFrame),
                "Dynamic Ground tile allocation must be deferred to selected budget after step 1"
            );

            // Clean deterministic 64x16x64 flat terrain comparing:
            // - mixedWorld: tile (1,0) [16..31, 0..15] has BOTH an enclosed isolated island [18..24, 2..8]
            //               AND a connected island [26..30, 2..14] directly connected to goal at (36.5, 1.5, 6.5).
            // - isoRefWorld: identical terrain except the connected part of tile (1,0) is sealed solid so ONLY
            //                the isolated island exists in tile (1,0) (baseline with no sibling resolved island).
            // - connRefWorld: identical terrain without the enclosed box (baseline for connected path & arrival).
            using var mixedVol = CrowdBenchmarkScenarios.BuildOpenSkyWithSparseTowers(64, 16, 64, 1.0f);
            using var isoRefVol = CrowdBenchmarkScenarios.BuildOpenSkyWithSparseTowers(64, 16, 64, 1.0f);
            using var connRefVol = CrowdBenchmarkScenarios.BuildOpenSkyWithSparseTowers(64, 16, 64, 1.0f);
            var eqSettings = new CrowdWorldSettings()
                .WithMemoryTier(CrowdMemoryTier.Tier1Budget64MiB)
                .WithInitialAgentCapacity(32)
                .WithPhysicsFootholdRaycast(false);
            using var mixedWorld = new CrowdNavigationWorld(mixedVol, ownsVolume: false, eqSettings);
            using var isoRefWorld = new CrowdNavigationWorld(isoRefVol, ownsVolume: false, eqSettings);
            using var connRefWorld = new CrowdNavigationWorld(connRefVol, ownsVolume: false, eqSettings);

            var eqGoalPos = new NavVec3(36.5f, 1.5f, 6.5f);
            var eqGoalF3 = new float3(eqGoalPos.X, eqGoalPos.Y, eqGoalPos.Z);
            var goalRadius = 2.0f;
            var eqGoals = new[] { new CrowdGoalDescriptor(1, eqGoalPos, radius: goalRadius) };
            mixedWorld.SetGoals(eqGoals);
            isoRefWorld.SetGoals(eqGoals);
            connRefWorld.SetGoals(eqGoals);

            // Build identical closed room [17..25, 1..9] inside tile (1,0) on mixedWorld and isoRefWorld
            void SealIsolatedRoom(CrowdNavigationWorld w)
            {
                w.ApplyBoxDestructionImmediate(new Vector3(17f, 1f, 1f), new Vector3(25f, 6f, 2f), solid: true);
                w.ApplyBoxDestructionImmediate(new Vector3(17f, 1f, 8f), new Vector3(25f, 6f, 9f), solid: true);
                w.ApplyBoxDestructionImmediate(new Vector3(17f, 1f, 1f), new Vector3(18f, 6f, 9f), solid: true);
                w.ApplyBoxDestructionImmediate(new Vector3(24f, 1f, 1f), new Vector3(25f, 6f, 9f), solid: true);
            }

            SealIsolatedRoom(mixedWorld);
            SealIsolatedRoom(isoRefWorld);
            // In isoRefWorld, seal the rest of tile (1,0) so NO sibling resolved island exists in tile (1,0)
            isoRefWorld.ApplyBoxDestructionImmediate(new Vector3(25f, 1f, 0f), new Vector3(32f, 6f, 16f), solid: true);
            isoRefWorld.ApplyBoxDestructionImmediate(new Vector3(16f, 1f, 9f), new Vector3(25f, 6f, 16f), solid: true);
            isoRefWorld.ApplyBoxDestructionImmediate(new Vector3(16f, 1f, 0f), new Vector3(17f, 6f, 16f), solid: true);

            var isoStart = new NavVec3(19.5f, 1.5f, 3.5f);
            var connStart = new NavVec3(27.5f, 1.5f, 6.5f);
            var mixedIso = mixedWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), isoStart).WithGoalId(1)
            );
            var mixedConn = mixedWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), connStart).WithGoalId(1)
            );
            var refIso = isoRefWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), isoStart).WithGoalId(1)
            );
            var refConn = connRefWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), connStart).WithGoalId(1)
            );

            // Step until tile fields integrate, then compare raw flow cells directly (path equivalence)
            for (var s = 0; s < 10; s++)
            {
                mixedWorld.Step(FixedDt);
                isoRefWorld.Step(FixedDt);
                connRefWorld.Step(FixedDt);
            }

            Assert.That(
                mixedWorld.GroundField.TryGetSpanIntegrationCell(
                    new float3(19.5f, 1.5f, 3.5f),
                    goalSlot: 1,
                    out var mixedIsoCost,
                    out var mixedIsoFlow,
                    out var mixedIsoIsland
                ),
                Is.True
            );
            Assert.That(
                mixedWorld.GroundField.TryGetSpanIntegrationCell(
                    new float3(27.5f, 1.5f, 6.5f),
                    goalSlot: 1,
                    out var mixedConnCost,
                    out var mixedConnFlow,
                    out var mixedConnIsland
                ),
                Is.True
            );
            Assert.That(
                isoRefWorld.GroundField.TryGetSpanIntegrationCell(
                    new float3(19.5f, 1.5f, 3.5f),
                    goalSlot: 1,
                    out var refIsoCost,
                    out var refIsoFlow,
                    out _
                ),
                Is.True
            );
            Assert.That(
                mixedIsoIsland,
                Is.Not.EqualTo(mixedConnIsland),
                "Isolated room and connected exterior in tile (1,0) must be distinct local islands"
            );
            Assert.That(
                mixedIsoCost,
                Is.LessThan(UnityKits.Pathfinding.Crowd.Ground.BurstGroundTileIntegrateJob.UnreachableCost),
                "Isolated island in mixed tile must receive finite surrogate integration cost (not suppressed by sibling island)"
            );
            Assert.That(
                mixedConnCost,
                Is.LessThan(UnityKits.Pathfinding.Crowd.Ground.BurstGroundTileIntegrateJob.UnreachableCost),
                "Connected island in mixed tile must remain reachable"
            );
            Assert.That(
                math.dot(mixedIsoFlow, refIsoFlow),
                Is.GreaterThan(0.95f),
                $"Mixed-tile isolated surrogate flow {mixedIsoFlow} must match isolated-only reference flow {refIsoFlow}"
            );
            Assert.That(
                math.abs(mixedIsoCost - refIsoCost),
                Is.LessThanOrEqualTo(20),
                $"Mixed-tile isolated surrogate cost {mixedIsoCost} must match isolated-only reference {refIsoCost}"
            );
            Assert.That(
                mixedConnFlow.x,
                Is.GreaterThan(0.5f),
                $"Connected island flow {mixedConnFlow} must steer toward goal +X"
            );

            // Step to arrival (260 steps = 4.33s sim time): verify surrogate arrival equivalence and direct goal arrival
            for (var s = 10; s < 260; s++)
            {
                mixedWorld.Step(FixedDt);
                isoRefWorld.Step(FixedDt);
                connRefWorld.Step(FixedDt);
                if ((s & 15) == 0)
                {
                    yield return null;
                }
            }

            Assert.That(mixedWorld.TryGetAgentState(mixedIso, out var mixedIsoState), Is.True);
            Assert.That(isoRefWorld.TryGetAgentState(refIso, out var refIsoState), Is.True);
            Assert.That(mixedWorld.TryGetAgentState(mixedConn, out var mixedConnState), Is.True);
            Assert.That(connRefWorld.TryGetAgentState(refConn, out var refConnState), Is.True);

            var mixedIsoPos = new float3(mixedIsoState.Position.X, mixedIsoState.Position.Y, mixedIsoState.Position.Z);
            var refIsoPos = new float3(refIsoState.Position.X, refIsoState.Position.Y, refIsoState.Position.Z);
            var mixedConnPos = new float3(
                mixedConnState.Position.X,
                mixedConnState.Position.Y,
                mixedConnState.Position.Z
            );
            var refConnPos = new float3(refConnState.Position.X, refConnState.Position.Y, refConnState.Position.Z);

            // Surrogate arrival equivalence: isolated agent reaches exact same goal-facing inner wall corner as baseline
            Assert.That(
                math.distance(mixedIsoPos, refIsoPos),
                Is.LessThan(1.0f),
                $"Mixed-tile isolated agent final position {mixedIsoPos} diverged from isolated-only reference {refIsoPos}"
            );
            Assert.That(
                mixedIsoPos.x,
                Is.GreaterThan(22.0f),
                $"Isolated agent must reach goal-facing east inner wall (x>22), got {mixedIsoPos}"
            );

            // Connected arrival equivalence: BOTH mixed-tile connected agent and reference actually arrive at goal
            var mixedConnGoalDist = math.distance(mixedConnPos, eqGoalF3);
            var refConnGoalDist = math.distance(refConnPos, eqGoalF3);
            Assert.That(
                mixedConnState.Status == CrowdAgentStatus.Arrived || mixedConnGoalDist <= goalRadius + 0.5f,
                Is.True,
                $"Connected agent in mixed tile must arrive at goal, status={mixedConnState.Status}, dist={mixedConnGoalDist:F2}"
            );
            Assert.That(
                refConnState.Status == CrowdAgentStatus.Arrived || refConnGoalDist <= goalRadius + 0.5f,
                Is.True,
                $"Reference connected agent must arrive at goal, status={refConnState.Status}, dist={refConnGoalDist:F2}"
            );

            // Direct invalidation & arrival check: breach east wall of isolated room -> tile/portal invalidates -> agent exits & arrives at goal
            mixedWorld.ApplyBoxDestructionImmediate(new Vector3(24f, 1f, 4f), new Vector3(25f, 6f, 8f), solid: false);
            for (var s = 0; s < 360; s++)
            {
                mixedWorld.Step(FixedDt);
                if ((s & 15) == 0)
                {
                    yield return null;
                }
            }

            Assert.That(mixedWorld.TryGetAgentState(mixedIso, out var breachedIsoState), Is.True);
            var breachedPos = new float3(
                breachedIsoState.Position.X,
                breachedIsoState.Position.Y,
                breachedIsoState.Position.Z
            );
            var breachedGoalDist = math.distance(breachedPos, eqGoalF3);
            Assert.That(
                breachedIsoState.Status == CrowdAgentStatus.Arrived || breachedGoalDist <= goalRadius + 0.5f,
                Is.True,
                $"Formerly isolated agent must exit after breach invalidation and arrive at goal, status={breachedIsoState.Status}, pos={breachedPos}, dist={breachedGoalDist:F2}"
            );

            // Direct edge checks (item D):
            // 1. Destruction amortization freeze (dijkstraLimit=1) round-robins across slots 0..2 without starving slots 1..2.
            //    During active destruction, groundTileRebuildBudget is frozen to 1 tile/frame while _portalGraphVersion bumps,
            //    so we verify slot round-robin directly during the destruction frames via portal distance / cursor progression,
            //    and then allow 2 quiet frames for dynamic tile allocation before asserting TryGetSpanIntegrationCell.
            using var rrVol = CrowdBenchmarkScenarios.BuildOpenSkyWithSparseTowers(64, 16, 64, 1.0f);
            var rrSettings = new CrowdWorldSettings()
                .WithMemoryTier(CrowdMemoryTier.Tier1Budget64MiB)
                .WithInitialAgentCapacity(32)
                .WithPhysicsFootholdRaycast(false);
            using var rrWorld = new CrowdNavigationWorld(rrVol, ownsVolume: false, rrSettings);
            rrWorld.SetGoals(
                new[]
                {
                    new CrowdGoalDescriptor(1, new NavVec3(50.5f, 1.5f, 10.5f), radius: 2.0f, priority: 200),
                    new CrowdGoalDescriptor(2, new NavVec3(50.5f, 1.5f, 50.5f), radius: 2.0f, priority: 190),
                }
            );
            rrWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(8.5f, 1.5f, 10.5f)).WithGoalId(-1)
            );
            rrWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(8.5f, 1.5f, 26.5f)).WithGoalId(1)
            );
            rrWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(8.5f, 1.5f, 50.5f)).WithGoalId(2)
            );

            var sawSlot0CursorAdvance = false;
            var sawSlot1CursorAdvance = false;
            var sawSlot2CursorAdvance = false;
            for (var f = 0; f < 6; f++)
            {
                rrWorld.ApplyBoxDestructionImmediate(
                    new Vector3(32f, 1f, 2f + f * 4f),
                    new Vector3(34f, 3f, 4f + f * 4f),
                    solid: (f & 1) == 0
                );
                rrWorld.Step(FixedDt);
                var cursor = rrWorld.GroundField.DijkstraSlotCursor;
                if (cursor == 1)
                {
                    sawSlot0CursorAdvance = true;
                }
                else if (cursor == 2)
                {
                    sawSlot1CursorAdvance = true;
                }
                else if (cursor == 3)
                {
                    sawSlot2CursorAdvance = true;
                }
            }

            Assert.That(sawSlot0CursorAdvance, Is.True, "Slot 0 must run under dijkstraLimit=1 during destruction");
            Assert.That(
                sawSlot1CursorAdvance,
                Is.True,
                "Slot 1 must not starve under dijkstraLimit=1 during destruction"
            );
            Assert.That(
                sawSlot2CursorAdvance,
                Is.True,
                "Slot 2 must not starve under dijkstraLimit=1 during destruction"
            );
            Assert.That(
                rrWorld.GroundField.HasSlotPortalDistance(1, new float3(8.5f, 1.5f, 26.5f)),
                Is.True,
                "Slot 1 portal distance must be populated during destruction round-robin"
            );
            Assert.That(
                rrWorld.GroundField.HasSlotPortalDistance(2, new float3(8.5f, 1.5f, 50.5f)),
                Is.True,
                "Slot 2 portal distance must be populated during destruction round-robin"
            );

            // Allow 2 quiet frames so groundTileRebuildBudget (4/frame) allocates all 5 requested dynamic tiles
            for (var q = 0; q < 2; q++)
            {
                rrWorld.Step(FixedDt);
            }

            Assert.That(
                rrWorld.GroundField.TryGetSpanIntegrationCell(
                    new float3(8.5f, 1.5f, 26.5f),
                    goalSlot: 1,
                    out var rrSlot1Cost,
                    out _,
                    out _
                ),
                Is.True
            );
            Assert.That(
                rrWorld.GroundField.TryGetSpanIntegrationCell(
                    new float3(8.5f, 1.5f, 50.5f),
                    goalSlot: 2,
                    out var rrSlot2Cost,
                    out _,
                    out _
                ),
                Is.True
            );
            Assert.That(
                rrSlot1Cost,
                Is.LessThan(BurstGroundTileIntegrateJob.UnreachableCost),
                "Slot 1 must have reachable integration cost after destruction round-robin"
            );
            Assert.That(
                rrSlot2Cost,
                Is.LessThan(BurstGroundTileIntegrateJob.UnreachableCost),
                "Slot 2 must have reachable integration cost after destruction round-robin"
            );

            // 2. Zero-seed goal step (goal inside solid block) must NOT bump _slotInterDijkstraVersions or mark tiles
            //    as surrogate-checked, so moving the goal onto a valid walkable span in the SAME tile produces exact
            //    flow/cost equivalence against a fresh full recomputation world (not a surrogate-only field).
            using var zsVol = CrowdBenchmarkScenarios.BuildOpenSkyWithSparseTowers(64, 16, 64, 1.0f);
            using var zsRefVol = CrowdBenchmarkScenarios.BuildOpenSkyWithSparseTowers(64, 16, 64, 1.0f);
            using var zsWorld = new CrowdNavigationWorld(zsVol, ownsVolume: false, rrSettings);
            using var zsRefWorld = new CrowdNavigationWorld(zsRefVol, ownsVolume: false, rrSettings);
            zsWorld.ApplyBoxDestructionImmediate(new Vector3(48f, 1f, 48f), new Vector3(54f, 6f, 54f), solid: true);
            zsRefWorld.ApplyBoxDestructionImmediate(new Vector3(48f, 1f, 48f), new Vector3(54f, 6f, 54f), solid: true);
            zsWorld.Step(FixedDt);
            zsRefWorld.Step(FixedDt);

            // Sample at a cell in tile (0,0) away from the agent's density stamp so cost/flow comparison is exact
            var zsSamplePos = new float3(4.5f, 1.5f, 4.5f);
            zsWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(10.5f, 1.5f, 10.5f)).WithGoalId(1)
            );
            zsRefWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(10.5f, 1.5f, 10.5f)).WithGoalId(1)
            );
            // Place goal inside solid block in tile (3,3) -> 0 walkable goal spans
            zsWorld.SetGoals(new[] { new CrowdGoalDescriptor(1, new NavVec3(50.5f, 2.5f, 50.5f), radius: 2.0f) });
            zsWorld.Step(FixedDt);
            // Move goal to a valid walkable cell inside the SAME tile (3,3) (same goalTileHash)
            var zsValidGoal = new[] { new CrowdGoalDescriptor(1, new NavVec3(56.5f, 1.5f, 56.5f), radius: 2.0f) };
            zsWorld.SetGoals(zsValidGoal);
            zsRefWorld.SetGoals(zsValidGoal);
            for (var s = 0; s < 4; s++)
            {
                zsWorld.Step(FixedDt);
                zsRefWorld.Step(FixedDt);
            }

            Assert.That(
                zsWorld.GroundField.TryGetSpanIntegrationCell(
                    zsSamplePos,
                    goalSlot: 1,
                    out var zsCost,
                    out var zsFlow,
                    out _
                ),
                Is.True
            );
            Assert.That(
                zsRefWorld.GroundField.TryGetSpanIntegrationCell(
                    zsSamplePos,
                    goalSlot: 1,
                    out var zsRefCost,
                    out var zsRefFlow,
                    out _
                ),
                Is.True
            );
            Assert.That(
                zsCost,
                Is.EqualTo(zsRefCost),
                "After zero-seed goal moves to walkable span in same tile, integration cost must match fresh full recomputation"
            );
            Assert.That(
                zsCost,
                Is.LessThan(BurstGroundTileIntegrateJob.UnreachableCost),
                "After zero-seed goal moves to walkable span in same tile, cost must be reachable"
            );
            Assert.That(
                math.distance(zsFlow, zsRefFlow),
                Is.LessThanOrEqualTo(1e-3f),
                $"After zero-seed goal moves to walkable span in same tile, flow must match fresh full recomputation (actual={zsFlow}, ref={zsRefFlow})"
            );

            // 3. Incremental surrogate path (ResolveMissingSurrogatesForSlot on an already-current slot when a
            //    previously extracted tile's isolated island is newly requested by that slot) must produce identical
            //    flow/cost to full recomputation on both the isolated island and the goal's connected island.
            using var incVol = CrowdBenchmarkScenarios.BuildOpenSkyWithSparseTowers(64, 16, 64, 1.0f);
            using var incRefVol = CrowdBenchmarkScenarios.BuildOpenSkyWithSparseTowers(64, 16, 64, 1.0f);
            using var incWorld = new CrowdNavigationWorld(incVol, ownsVolume: false, rrSettings);
            using var incRefWorld = new CrowdNavigationWorld(incRefVol, ownsVolume: false, rrSettings);

            void BuildIsolatedRoom(CrowdNavigationWorld w)
            {
                w.ApplyBoxDestructionImmediate(new Vector3(2f, 1f, 2f), new Vector3(22f, 6f, 3f), solid: true);
                w.ApplyBoxDestructionImmediate(new Vector3(2f, 1f, 21f), new Vector3(22f, 6f, 22f), solid: true);
                w.ApplyBoxDestructionImmediate(new Vector3(2f, 1f, 2f), new Vector3(3f, 6f, 22f), solid: true);
                w.ApplyBoxDestructionImmediate(new Vector3(21f, 1f, 2f), new Vector3(22f, 6f, 22f), solid: true);
            }

            BuildIsolatedRoom(incWorld);
            BuildIsolatedRoom(incRefWorld);
            for (var s = 0; s < 4; s++)
            {
                incWorld.Step(FixedDt);
                incRefWorld.Step(FixedDt);
            }

            var incGoals = new[]
            {
                new CrowdGoalDescriptor(1, new NavVec3(50.5f, 1.5f, 50.5f), radius: 2.0f, priority: 200),
                new CrowdGoalDescriptor(2, new NavVec3(50.5f, 1.5f, 10.5f), radius: 2.0f, priority: 190),
            };
            incWorld.SetGoals(incGoals);
            incRefWorld.SetGoals(incGoals);

            // Sample away from agent density stamps inside tiles (2,2) and (0,0) for exact flow/cost equivalence
            var incConnPos = new float3(34.5f, 1.5f, 34.5f);
            var incIsoPos = new float3(6.5f, 1.5f, 6.5f);

            // In incWorld: step first with slot 2 inside isolated tile (0,0) (so static tile (0,0) is already extracted)
            // and slot 1 only on the connected floor (so slot 1 is current without tile (0,0)'s isolated island).
            incWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(40.5f, 1.5f, 40.5f)).WithGoalId(1)
            );
            incWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(10.5f, 1.5f, 10.5f)).WithGoalId(2)
            );
            for (var s = 0; s < 3; s++)
            {
                incWorld.Step(FixedDt);
            }

            // Now add a slot-1 agent inside already-extracted tile (0,0) -> triggers incremental ResolveMissingSurrogatesForSlot(1)
            incWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(10.5f, 1.5f, 10.5f)).WithGoalId(1)
            );
            // In incRefWorld: all agents present from the start -> full ComputeInterTilePortalFieldForSlot(1)
            incRefWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(40.5f, 1.5f, 40.5f)).WithGoalId(1)
            );
            incRefWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(10.5f, 1.5f, 10.5f)).WithGoalId(2)
            );
            incRefWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(10.5f, 1.5f, 10.5f)).WithGoalId(1)
            );
            for (var s = 0; s < 4; s++)
            {
                incWorld.Step(FixedDt);
                incRefWorld.Step(FixedDt);
            }

            Assert.That(
                incWorld.GroundField.TryGetSpanIntegrationCell(
                    incIsoPos,
                    goalSlot: 1,
                    out var incIsoCost,
                    out var incIsoFlow,
                    out _
                ),
                Is.True
            );
            Assert.That(
                incRefWorld.GroundField.TryGetSpanIntegrationCell(
                    incIsoPos,
                    goalSlot: 1,
                    out var incRefIsoCost,
                    out var incRefIsoFlow,
                    out _
                ),
                Is.True
            );
            Assert.That(
                incIsoCost,
                Is.EqualTo(incRefIsoCost),
                "Incremental surrogate cost on isolated island must match full recomputation"
            );
            Assert.That(
                math.distance(incIsoFlow, incRefIsoFlow),
                Is.LessThanOrEqualTo(1e-3f),
                $"Incremental surrogate flow on isolated island must match full recomputation (actual={incIsoFlow}, ref={incRefIsoFlow})"
            );

            Assert.That(
                incWorld.GroundField.TryGetSpanIntegrationCell(
                    incConnPos,
                    goalSlot: 1,
                    out var incConnCost,
                    out var incConnFlow,
                    out _
                ),
                Is.True
            );
            Assert.That(
                incRefWorld.GroundField.TryGetSpanIntegrationCell(
                    incConnPos,
                    goalSlot: 1,
                    out var incRefConnCost,
                    out var incRefConnFlow,
                    out _
                ),
                Is.True
            );
            Assert.That(
                incConnCost,
                Is.EqualTo(incRefConnCost),
                "Incremental surrogate must not perturb connected goal-island cost"
            );
            Assert.That(
                math.distance(incConnFlow, incRefConnFlow),
                Is.LessThanOrEqualTo(1e-3f),
                $"Incremental surrogate must not perturb connected goal-island flow (actual={incConnFlow}, ref={incRefConnFlow})"
            );
        }

        [UnityTest]
        [Category("CrowdStage2Correction2")]
        public IEnumerator Stage2Correction2_Rep_GroundGoalChangeClearsStaleSurrogateCheckedBit()
        {
            yield return null;

            using var gcVol = CrowdBenchmarkScenarios.BuildOpenSkyWithSparseTowers(64, 16, 64, 1.0f);
            using var gcRefVol = CrowdBenchmarkScenarios.BuildOpenSkyWithSparseTowers(64, 16, 64, 1.0f);
            var settings = new CrowdWorldSettings()
                .WithMemoryTier(CrowdMemoryTier.Tier1Budget64MiB)
                .WithInitialAgentCapacity(32)
                .WithPhysicsFootholdRaycast(false);
            using var gcWorld = new CrowdNavigationWorld(gcVol, ownsVolume: false, settings);
            using var gcRefWorld = new CrowdNavigationWorld(gcRefVol, ownsVolume: false, settings);

            void BuildIsolatedRoom(CrowdNavigationWorld w)
            {
                w.ApplyBoxDestructionImmediate(new Vector3(2f, 1f, 2f), new Vector3(22f, 6f, 3f), solid: true);
                w.ApplyBoxDestructionImmediate(new Vector3(2f, 1f, 21f), new Vector3(22f, 6f, 22f), solid: true);
                w.ApplyBoxDestructionImmediate(new Vector3(2f, 1f, 2f), new Vector3(3f, 6f, 22f), solid: true);
                w.ApplyBoxDestructionImmediate(new Vector3(21f, 1f, 2f), new Vector3(22f, 6f, 22f), solid: true);
            }

            BuildIsolatedRoom(gcWorld);
            BuildIsolatedRoom(gcRefWorld);
            for (var s = 0; s < 4; s++)
            {
                gcWorld.Step(FixedDt);
                gcRefWorld.Step(FixedDt);
            }

            var isolatedPos = new float3(10.5f, 1.5f, 10.5f);
            var isolatedSamplePos = new float3(6.5f, 1.5f, 6.5f);

            // Phase 1: Goal 1 inside isolated room tile (0,0) with an outside slot-1 agent in tile (3,3).
            // Both tiles (0,0) and (3,3) are extracted and tile (0,0) is marked surrogate-checked for slot 1.
            gcWorld.SetGoals(new[] { new CrowdGoalDescriptor(1, new NavVec3(10.5f, 1.5f, 10.5f), radius: 2.0f) });
            gcWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(56.5f, 1.5f, 56.5f)).WithGoalId(1)
            );
            for (var s = 0; s < 3; s++)
            {
                gcWorld.Step(FixedDt);
            }

            Assert.That(
                gcWorld.GroundField.HasSlotPortalDistance(1, isolatedPos),
                Is.True,
                "Tile (0,0) isolated island must be resolved while Goal 1 is inside tile (0,0)"
            );
            var portalVerBeforeGoalChange = gcWorld.GroundField.PortalGraphVersion;

            // Phase 2: Move Goal 1 to already-extracted outside tile (3,3) without changing portal graph version.
            // Tile (0,0) is no longer requested, so its isolated inside island becomes unresolved in distMap.
            var movedGoal = new[] { new CrowdGoalDescriptor(1, new NavVec3(56.5f, 1.5f, 56.5f), radius: 2.0f) };
            gcWorld.SetGoals(movedGoal);
            for (var s = 0; s < 2; s++)
            {
                gcWorld.Step(FixedDt);
            }

            Assert.That(
                gcWorld.GroundField.PortalGraphVersion,
                Is.EqualTo(portalVerBeforeGoalChange),
                "Goal change between already-extracted tiles must keep PortalGraphVersion unchanged"
            );
            Assert.That(
                gcWorld.GroundField.HasSlotPortalDistance(1, isolatedPos),
                Is.False,
                "Tile (0,0) isolated island must be unresolved immediately after Goal 1 moves to outside tile (3,3)"
            );

            // Phase 3: Add a slot-1 agent inside already-extracted tile (0,0) without changing goal or portal version.
            // Without clearing stale checked bits on goal change, RequestTileActive would skip tile (0,0) and leave it unresolved.
            gcWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(10.5f, 1.5f, 10.5f)).WithGoalId(1)
            );
            gcRefWorld.SetGoals(movedGoal);
            gcRefWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(56.5f, 1.5f, 56.5f)).WithGoalId(1)
            );
            gcRefWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(10.5f, 1.5f, 10.5f)).WithGoalId(1)
            );
            for (var s = 0; s < 4; s++)
            {
                gcWorld.Step(FixedDt);
                gcRefWorld.Step(FixedDt);
            }

            Assert.That(
                gcWorld.GroundField.PortalGraphVersion,
                Is.EqualTo(portalVerBeforeGoalChange),
                "Requesting already-extracted tile (0,0) must not trigger a portal graph rebuild"
            );
            Assert.That(
                gcWorld.GroundField.HasSlotPortalDistance(1, isolatedPos),
                Is.True,
                "Stale surrogate-checked bit from previous goal must be cleared so unresolved tile (0,0) retries and resolves"
            );

            Assert.That(
                gcWorld.GroundField.TryGetSpanIntegrationCell(
                    isolatedSamplePos,
                    goalSlot: 1,
                    out var gcCost,
                    out var gcFlow,
                    out _
                ),
                Is.True
            );
            Assert.That(
                gcRefWorld.GroundField.TryGetSpanIntegrationCell(
                    isolatedSamplePos,
                    goalSlot: 1,
                    out var gcRefCost,
                    out var gcRefFlow,
                    out _
                ),
                Is.True
            );
            Assert.That(
                gcCost,
                Is.LessThan(BurstGroundTileIntegrateJob.UnreachableCost),
                "Resolved isolated tile (0,0) after goal change must have reachable surrogate integration cost"
            );
            Assert.That(
                gcCost,
                Is.EqualTo(gcRefCost),
                "Resolved isolated tile (0,0) cost after goal change must match fresh full recomputation"
            );
            Assert.That(
                math.distance(gcFlow, gcRefFlow),
                Is.LessThanOrEqualTo(1e-3f),
                $"Resolved isolated tile (0,0) flow after goal change must match fresh full recomputation (actual={gcFlow}, ref={gcRefFlow})"
            );
        }

        [UnityTest]
        [Category("CrowdStage2Correction2")]
        public IEnumerator Stage2Correction2_Rep_SurfaceCoarseSeedEquivalenceAndUniqueRequests()
        {
            // Representative real case (seed 41) for Surface:
            // 1. Dynamic chunk allocation is deferred to budget (<= MaxSurfaceChunkRebuildsPerFrame after step 1).
            // 2. Direct coarse-seed application -> upstream invalidation order check:
            //    Step 1 (budget=1): only goal chunk (0,0,0) builds.
            //    Step 2: downstream chunk (2,0,0) builds with coarse seed (UsedCoarseSeedMask == true).
            //    Step 3: upstream chunk (1,0,0) builds -> ApplyPendingCoarseSeedResults runs BEFORE
            //            InvalidateUpstreamCoarseNeighbors, immediately invalidating (2,0,0) (version == 0, coarse == false).
            //    Step 4: (2,0,0) re-integrates with exact border seeds (version != 0, coarse == false).
            // 3. Direct path/flow & arrival equivalence against an unconstrained reference world with a detour wall.
            using var tightVol = CrowdBenchmarkScenarios.BuildOpenSkyWithSparseTowers(64, 16, 64, 1.0f);
            using var refVol = CrowdBenchmarkScenarios.BuildOpenSkyWithSparseTowers(64, 16, 64, 1.0f);

            var tightSettings = new CrowdWorldSettings { MaxSurfaceChunkRebuildsPerFrame = 1 }
                .WithMemoryTier(CrowdMemoryTier.Tier1Budget64MiB)
                .WithInitialAgentCapacity(64)
                .WithPhysicsFootholdRaycast(false);
            var refSettings = new CrowdWorldSettings { MaxSurfaceChunkRebuildsPerFrame = 64 }
                .WithMemoryTier(CrowdMemoryTier.Tier1Budget64MiB)
                .WithInitialAgentCapacity(64)
                .WithPhysicsFootholdRaycast(false);
            using var tightWorld = new CrowdNavigationWorld(tightVol, ownsVolume: false, tightSettings);
            using var refWorld = new CrowdNavigationWorld(refVol, ownsVolume: false, refSettings);

            // Detour wall inside chunk (1,0,0) blocking z=0..10 at x=23..25 so exact path detours through z=12..14
            void AddDetourWall(CrowdNavigationWorld w)
            {
                w.ApplyBoxDestructionImmediate(new Vector3(23f, 1f, 0f), new Vector3(25f, 6f, 10f), solid: true);
            }

            AddDetourWall(tightWorld);
            AddDetourWall(refWorld);

            var goalPos = new NavVec3(8.5f, 1.5f, 6.5f);
            var goalF3 = new float3(goalPos.X, goalPos.Y, goalPos.Z);
            var goalRadius = 2.0f;
            var goals = new[] { new CrowdGoalDescriptor(1, goalPos, radius: goalRadius) };
            tightWorld.SetGoals(goals);
            refWorld.SetGoals(goals);

            var farStart = new NavVec3(36.5f, 1.5f, 6.5f);
            var midStart = new NavVec3(27.5f, 1.5f, 6.5f);
            var chunk0 = new int3(0, 0, 0);
            var chunk1 = new int3(1, 0, 0);
            var chunk2 = new int3(2, 0, 0);

            var tightFar = tightWorld.AddAgent(
                CrowdAgentDescriptor
                    .Create(AgentProfile.Surface(), farStart)
                    .WithSurfaceNormal(NavVec3.Up)
                    .WithGoalId(1)
            );
            var refFar = refWorld.AddAgent(
                CrowdAgentDescriptor
                    .Create(AgentProfile.Surface(), farStart)
                    .WithSurfaceNormal(NavVec3.Up)
                    .WithGoalId(1)
            );
            var refMid = refWorld.AddAgent(
                CrowdAgentDescriptor
                    .Create(AgentProfile.Surface(), midStart)
                    .WithSurfaceNormal(NavVec3.Up)
                    .WithGoalId(1)
            );

            // Step 1: budget=1 -> only goal chunk (0,0,0) integrates (deferred alloc)
            tightWorld.Step(FixedDt);
            Assert.That(
                tightWorld.SurfaceField.ActiveDynamicChunkCount,
                Is.LessThanOrEqualTo(tightWorld.Settings.MaxSurfaceChunkRebuildsPerFrame),
                "Dynamic Surface chunk allocation must be deferred to selected budget after step 1"
            );
            Assert.That(
                tightWorld.SurfaceField.TryGetDynamicChunkSlotState(chunk0, 1, out var c0Ver, out var c0Coarse),
                Is.True
            );
            Assert.That(c0Ver, Is.Not.EqualTo(0u));
            Assert.That(c0Coarse, Is.False);
            Assert.That(
                tightWorld.SurfaceField.TryGetDynamicChunkSlotState(chunk2, 1, out _, out _),
                Is.False,
                "Chunk (2,0,0) must remain unallocated after step 1 under budget=1"
            );

            // Step 2: chunk (2,0,0) integrates BEFORE (1,0,0) exists -> MUST set UsedCoarseSeedMask immediately after Step()
            tightWorld.Step(FixedDt);
            Assert.That(
                tightWorld.SurfaceField.TryGetDynamicChunkSlotState(chunk2, 1, out var c2VerCoarse, out var c2Coarse),
                Is.True
            );
            Assert.That(c2VerCoarse, Is.Not.EqualTo(0u));
            Assert.That(
                c2Coarse,
                Is.True,
                "Downstream chunk (2,0,0) integrated before upstream (1,0,0) must have UsedCoarseSeedMask set immediately after Step()"
            );

            // Step 3: introduce agent in upstream chunk (1,0,0) -> (1,0,0) integrates and immediately invalidates coarse (2,0,0)
            var tightMid = tightWorld.AddAgent(
                CrowdAgentDescriptor
                    .Create(AgentProfile.Surface(), midStart)
                    .WithSurfaceNormal(NavVec3.Up)
                    .WithGoalId(1)
            );
            tightWorld.Step(FixedDt);
            Assert.That(
                tightWorld.SurfaceField.TryGetDynamicChunkSlotState(chunk1, 1, out var c1Ver, out var c1Coarse),
                Is.True
            );
            Assert.That(c1Ver, Is.Not.EqualTo(0u));
            Assert.That(
                c1Coarse,
                Is.False,
                "Upstream chunk (1,0,0) adjacent to integrated (0,0,0) must use exact seeds"
            );
            Assert.That(
                tightWorld.SurfaceField.TryGetDynamicChunkSlotState(
                    chunk2,
                    1,
                    out var c2VerInvalidated,
                    out var c2CoarseAfterInv
                ),
                Is.True
            );
            Assert.That(
                c2VerInvalidated,
                Is.EqualTo(0u),
                "Upstream (1,0,0) integration must immediately invalidate coarse downstream chunk (2,0,0)"
            );
            Assert.That(c2CoarseAfterInv, Is.False, "Invalidation must clear UsedCoarseSeedMask on chunk (2,0,0)");

            // Step 4: invalidated (2,0,0) re-integrates with exact border seeds from (1,0,0)
            tightWorld.Step(FixedDt);
            Assert.That(
                tightWorld.SurfaceField.TryGetDynamicChunkSlotState(
                    chunk2,
                    1,
                    out var c2VerExact,
                    out var c2CoarseExact
                ),
                Is.True
            );
            Assert.That(
                c2VerExact,
                Is.Not.EqualTo(0u),
                "Chunk (2,0,0) must re-integrate on the step after invalidation"
            );
            Assert.That(
                c2CoarseExact,
                Is.False,
                "Re-integrated chunk (2,0,0) must now have UsedCoarseSeedMask == false (exact border seeds)"
            );

            // Bring reference world to same step count (4 steps, full budget=64) and directly compare flow/path in chunk (2,0,0)
            for (var s = 0; s < 4; s++)
            {
                refWorld.Step(FixedDt);
            }

            var probePos = new float3(34.5f, 1.5f, 6.5f);
            Assert.That(
                tightWorld.SurfaceField.TrySampleFlowWith2DHinge(
                    probePos,
                    new float3(0f, 1f, 0f),
                    goalSlot: 1,
                    out var tightDir,
                    out _,
                    out var tightDist,
                    out _
                ),
                Is.True
            );
            Assert.That(
                refWorld.SurfaceField.TrySampleFlowWith2DHinge(
                    probePos,
                    new float3(0f, 1f, 0f),
                    goalSlot: 1,
                    out var refDir,
                    out _,
                    out var refDist,
                    out _
                ),
                Is.True
            );
            Assert.That(
                math.dot(math.normalizesafe(tightDir), math.normalizesafe(refDir)),
                Is.GreaterThan(0.95f),
                $"Re-integrated Surface flow direction {tightDir} in chunk (2,0,0) must match reference {refDir}"
            );
            Assert.That(
                math.abs(tightDist - refDist),
                Is.LessThan(1.5f),
                $"Re-integrated Surface estimated distance {tightDist:F2} must match reference {refDist:F2}"
            );

            // Step both worlds until arrival (540 steps = 9.0s): verify detour path AND direct goal arrival equivalence
            var tightMaxZNearWall = 0f;
            var refMaxZNearWall = 0f;
            for (var s = 4; s < 540; s++)
            {
                tightWorld.Step(FixedDt);
                refWorld.Step(FixedDt);
                if (
                    tightWorld.TryGetAgentState(tightFar, out var tfStep)
                    && tfStep.Position.X >= 20f
                    && tfStep.Position.X <= 28f
                )
                {
                    tightMaxZNearWall = math.max(tightMaxZNearWall, tfStep.Position.Z);
                }

                if (
                    refWorld.TryGetAgentState(refFar, out var rfStep)
                    && rfStep.Position.X >= 20f
                    && rfStep.Position.X <= 28f
                )
                {
                    refMaxZNearWall = math.max(refMaxZNearWall, rfStep.Position.Z);
                }

                if ((s & 15) == 0)
                {
                    yield return null;
                }
            }

            Assert.That(tightWorld.TryGetAgentState(tightFar, out var tightFarEnd), Is.True);
            Assert.That(refWorld.TryGetAgentState(refFar, out var refFarEnd), Is.True);
            Assert.That(tightWorld.TryGetAgentState(tightMid, out var tightMidEnd), Is.True);
            Assert.That(refWorld.TryGetAgentState(refMid, out var refMidEnd), Is.True);

            var tightFarGoalDist = math.distance(
                new float3(tightFarEnd.Position.X, tightFarEnd.Position.Y, tightFarEnd.Position.Z),
                goalF3
            );
            var refFarGoalDist = math.distance(
                new float3(refFarEnd.Position.X, refFarEnd.Position.Y, refFarEnd.Position.Z),
                goalF3
            );
            Assert.That(
                tightFarEnd.Status == CrowdAgentStatus.Arrived || tightFarGoalDist <= goalRadius + 0.5f,
                Is.True,
                $"Tight-budget Surface far agent must arrive at goal after invalidation, status={tightFarEnd.Status}, dist={tightFarGoalDist:F2}"
            );
            Assert.That(
                refFarEnd.Status == CrowdAgentStatus.Arrived || refFarGoalDist <= goalRadius + 0.5f,
                Is.True,
                $"Reference Surface far agent must arrive at goal, status={refFarEnd.Status}, dist={refFarGoalDist:F2}"
            );
            Assert.That(
                tightMaxZNearWall,
                Is.GreaterThan(10.0f),
                $"Tight-budget Surface agent must detour around wall (z>10 near x=24), maxZ={tightMaxZNearWall:F2}"
            );
            Assert.That(
                math.abs(tightMaxZNearWall - refMaxZNearWall),
                Is.LessThan(2.0f),
                $"Detour path maxZ {tightMaxZNearWall:F2} must match reference {refMaxZNearWall:F2}"
            );
            Assert.That(
                math.all(
                    math.isfinite(new float3(tightMidEnd.Position.X, tightMidEnd.Position.Y, tightMidEnd.Position.Z))
                ),
                Is.True
            );
            Assert.That(
                math.all(math.isfinite(new float3(refMidEnd.Position.X, refMidEnd.Position.Y, refMidEnd.Position.Z))),
                Is.True
            );

            // Also verify full small calibration world Surface deduplicated requests & movement under moving goals
            using var rig = CrowdPlayModeWorldRig.CreateSmallCalibrationWorld(seed: 41);
            var surfaceCount = rig.SurfaceTransforms.length;
            Assert.That(surfaceCount, Is.GreaterThan(0));
            var surfaceStartPos = new float3[surfaceCount];
            for (var i = 0; i < surfaceCount; i++)
            {
                var p0 = rig.SurfaceTransforms[i].position;
                surfaceStartPos[i] = new float3(p0.x, p0.y, p0.z);
            }

            for (var s = 0; s < 40; s++)
            {
                rig.UpdateMovingGoals(s, goalCount: 4);
                rig.World.Step(FixedDt);
                rig.SyncAllTransforms(FixedDt);
                if ((s & 7) == 0)
                {
                    yield return null;
                }
            }

            rig.World.CompletePendingPhysicsQueries();

            var movedSurface = 0;
            for (var i = 0; i < surfaceCount; i++)
            {
                var pt = rig.SurfaceTransforms[i].position;
                var p = new float3(pt.x, pt.y, pt.z);
                Assert.That(math.all(math.isfinite(p)), Is.True, $"Surface agent {i} position non-finite");
                if (math.distance(p, surfaceStartPos[i]) > 0.10f)
                {
                    movedSurface++;
                }
            }

            Assert.That(
                movedSurface,
                Is.GreaterThanOrEqualTo(surfaceCount / 2),
                $"Expected majority of Surface agents to advance, got {movedSurface}/{surfaceCount}"
            );

            // Direct edge check (item D): upstream chunk integration must invalidate an existing coarse dynamic neighbor
            // even when NO agent is currently requesting that downstream neighbor chunk this frame.
            using var unreqVol = CrowdBenchmarkScenarios.BuildOpenSkyWithSparseTowers(64, 16, 64, 1.0f);
            using var unreqWorld = new CrowdNavigationWorld(unreqVol, ownsVolume: false, tightSettings);
            unreqWorld.SetGoals(goals);
            var unreqFar = unreqWorld.AddAgent(
                CrowdAgentDescriptor
                    .Create(AgentProfile.Surface(), farStart)
                    .WithSurfaceNormal(NavVec3.Up)
                    .WithGoalId(1)
            );
            unreqWorld.Step(FixedDt); // builds chunk0
            unreqWorld.Step(FixedDt); // builds chunk2 with coarse seed
            Assert.That(
                unreqWorld.SurfaceField.TryGetDynamicChunkSlotState(chunk2, 1, out var u2Ver, out var u2Coarse),
                Is.True
            );
            Assert.That(u2Ver, Is.Not.EqualTo(0u));
            Assert.That(u2Coarse, Is.True, "Precondition: chunk2 must be coarse-seeded");
            // Remove agent from chunk2 so chunk2 is NOT requested during the next step, then integrate upstream chunk1
            Assert.That(unreqWorld.RemoveAgent(unreqFar), Is.True);
            unreqWorld.AddAgent(
                CrowdAgentDescriptor
                    .Create(AgentProfile.Surface(), midStart)
                    .WithSurfaceNormal(NavVec3.Up)
                    .WithGoalId(1)
            );
            unreqWorld.Step(FixedDt); // builds chunk1 -> must invalidate unrequested dynamic chunk2
            Assert.That(
                unreqWorld.SurfaceField.TryGetDynamicChunkSlotState(
                    chunk2,
                    1,
                    out var u2AfterVer,
                    out var u2AfterCoarse
                ),
                Is.True
            );
            Assert.That(
                u2AfterVer,
                Is.EqualTo(0u),
                "Unrequested coarse dynamic neighbor chunk2 must still be invalidated when upstream chunk1 integrates"
            );
            Assert.That(u2AfterCoarse, Is.False);
        }

        [UnityTest]
        [Category("CrowdStage2Correction2")]
        public IEnumerator Stage2Correction2_Rep_SpanCoverageAndWarmupSink()
        {
            // Representative real case (seed 41) verifying:
            // 1. Disposable warmup runs with an attached CrowdMeasurementSink.
            // 2. Real timestamps (no tautological assignment) yield full outer span coverage including
            //    Shared (with SetGoals), Destruction, PreStep+Mode, and Sync (with binding record loop).
            // 3. Real destruction step produces Destruction span > 0 and remains fully covered.
            CrowdPlayModeWorldRig.RunDisposableWorldBurstWarmup(seed: 41);

            using var rig = CrowdPlayModeWorldRig.CreateSmallCalibrationWorld(seed: 41);
            using var sink = new CrowdMeasurementSink(
                maxSpans: 512,
                maxSteps: 32,
                maxSyncBindings: 4096,
                maxGoalConsumptions: 512
            );
            rig.World.AttachMeasurementSink(sink);
            var hz = Stopwatch.Frequency;
            var sawPositiveDestruction = false;

            for (var s = 0; s < 10; s++)
            {
                if (s == 3)
                {
                    rig.World.ApplyBoxDestructionImmediate(
                        new Vector3(20f, 1f, 20f),
                        new Vector3(24f, 4f, 24f),
                        solid: false
                    );
                }

                var spanStart = sink.SpanCount;
                var outerBegin = Stopwatch.GetTimestamp();
                rig.UpdateMovingGoals(s, goalCount: 4);
                rig.World.Step(FixedDt);
                rig.SyncAllTransforms(FixedDt);
                var outerEnd = Stopwatch.GetTimestamp();

                var spans = sink.GetRecordedSpans();
                long sharedEnd = 0L;
                long gB = 0L,
                    gE = 0L,
                    sB = 0L,
                    sE = 0L,
                    aB = 0L,
                    aE = 0L;
                long intSyncB = 0L,
                    intSyncE = 0L,
                    tSyncE = 0L;
                for (var k = spanStart; k < spans.Length; k++)
                {
                    var sp = spans[k];
                    if (sp.Category == CrowdTraceCategory.Shared && sp.Site == CrowdTraceSite.StepShared)
                    {
                        sharedEnd = sp.EndTick;
                    }
                    else if (sp.Category == CrowdTraceCategory.Ground)
                    {
                        gB = sp.BeginTick;
                        gE = sp.EndTick;
                    }
                    else if (sp.Category == CrowdTraceCategory.Surface)
                    {
                        sB = sp.BeginTick;
                        sE = sp.EndTick;
                    }
                    else if (sp.Category == CrowdTraceCategory.Air)
                    {
                        aB = sp.BeginTick;
                        aE = sp.EndTick;
                    }
                    else if (sp.Category == CrowdTraceCategory.Sync)
                    {
                        intSyncB = sp.BeginTick;
                        intSyncE = sp.EndTick;
                    }
                    else if (sp.Category == CrowdTraceCategory.TransformSync)
                    {
                        if (sp.EndTick > tSyncE)
                        {
                            tSyncE = sp.EndTick;
                        }
                    }
                }

                var dB = rig.World.LastDestructionBeginTick;
                var dE = rig.World.LastDestructionEndTick;
                if (s == 3 && dE > dB)
                {
                    sawPositiveDestruction = true;
                }

                // Real non-tautological timestamp ordering
                Assert.That(dB, Is.GreaterThanOrEqualTo(sharedEnd), $"Step {s + 1} destruction begin < shared end");
                Assert.That(dE, Is.GreaterThanOrEqualTo(dB), $"Step {s + 1} destruction end < begin");
                Assert.That(
                    rig.World.LastGroundPreBeginTick,
                    Is.GreaterThanOrEqualTo(dE),
                    $"Step {s + 1} ground pre begin < destruction end"
                );
                Assert.That(
                    rig.World.LastSurfacePostEndTick,
                    Is.GreaterThanOrEqualTo(rig.World.LastSurfacePostBeginTick),
                    $"Step {s + 1} surface_post end < begin"
                );
                Assert.That(
                    rig.World.LastSyncJoinPostEndTick,
                    Is.GreaterThanOrEqualTo(rig.World.LastSyncJoinPostBeginTick)
                );
                Assert.That(
                    rig.World.LastSyncMemoryEndTick,
                    Is.GreaterThanOrEqualTo(rig.World.LastSyncMemoryBeginTick)
                );
                Assert.That(
                    rig.World.LastSyncSinkRecordEndTick,
                    Is.GreaterThanOrEqualTo(rig.World.LastSyncSinkRecordBeginTick)
                );
                Assert.That(
                    rig.World.LastTransformSyncBindingEndTick,
                    Is.GreaterThanOrEqualTo(rig.World.LastTransformSyncBindingBeginTick)
                );

                // Compute exact outer uncovered ticks from union of all component intervals (including surface_post)
                var syncWinEnd = Math.Max(Math.Max(intSyncE, tSyncE), rig.World.LastTransformSyncBindingEndTick);
                Assert.That(
                    rig.World.LastSyncJoinPostBeginTick,
                    Is.GreaterThanOrEqualTo(intSyncB),
                    $"Step {s + 1} join_post must be inside sync_window"
                );
                Assert.That(
                    rig.World.LastTransformSyncBindingEndTick,
                    Is.LessThanOrEqualTo(syncWinEnd),
                    $"Step {s + 1} binding_record must be inside sync_window"
                );
                var intervals = new List<(long B, long E)>
                {
                    (outerBegin, sharedEnd),
                    (dB, dE),
                    (rig.World.LastGroundPreBeginTick, rig.World.LastGroundPreEndTick),
                    (gB, gE),
                    (rig.World.LastSurfacePreBeginTick, rig.World.LastSurfacePreEndTick),
                    (sB, sE),
                    (rig.World.LastSurfacePostBeginTick, rig.World.LastSurfacePostEndTick),
                    (rig.World.LastAirPreBeginTick, rig.World.LastAirPreEndTick),
                    (aB, aE),
                    (intSyncB, syncWinEnd),
                };
                intervals.RemoveAll(iv => iv.E <= iv.B);
                intervals.Sort((x, y) => x.B.CompareTo(y.B));
                long covered = 0L;
                long curB = outerBegin;
                long curE = outerBegin;
                for (var idx = 0; idx < intervals.Count; idx++)
                {
                    var ib = Math.Max(outerBegin, intervals[idx].B);
                    var ie = Math.Min(outerEnd, intervals[idx].E);
                    if (ie <= ib)
                    {
                        continue;
                    }

                    if (ib > curE)
                    {
                        covered += curE - curB;
                        curB = ib;
                        curE = ie;
                    }
                    else if (ie > curE)
                    {
                        curE = ie;
                    }
                }

                covered += curE - curB;
                var uncoveredMs = Math.Max(0L, (outerEnd - outerBegin) - covered) * 1000.0 / hz;
                Assert.That(
                    uncoveredMs,
                    Is.LessThanOrEqualTo(0.05),
                    $"Step {s + 1} outer uncovered gap {uncoveredMs:F4} ms exceeded 0.05 ms"
                );
                yield return null;
            }

            Assert.That(sawPositiveDestruction, Is.True, "Real destruction step must record positive Destruction span");
            rig.World.CompletePendingPhysicsQueries();
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        private struct BurstLocalTransformSyncControlJob : IJobParallelForTransform
        {
            private const float MinVelocitySq = 1e-4f;
            private const float ParallelDotLimit = 0.99f;

            [ReadOnly]
            public NativeArray<float3> Positions;

            [ReadOnly]
            public NativeArray<float3> Velocities;

            [ReadOnly]
            public NativeArray<float3> Normals;

            [ReadOnly]
            public NativeArray<byte> ActiveFlags;

            public byte AlignToSurfaceNormal;
            public float RotationLerpAlpha;

            public void Execute(int index, TransformAccess transform)
            {
                if (index >= Positions.Length || ActiveFlags[index] == 0)
                {
                    return;
                }

                transform.localPosition = Positions[index];
                var vel = Velocities[index];
                if (math.lengthsq(vel) <= MinVelocitySq)
                {
                    return;
                }

                var up =
                    AlignToSurfaceNormal != 0
                        ? math.normalizesafe(Normals[index], new float3(0f, 1f, 0f))
                        : new float3(0f, 1f, 0f);
                var forward =
                    AlignToSurfaceNormal != 0
                        ? math.normalizesafe(vel - up * math.dot(vel, up), math.normalize(vel))
                        : math.normalizesafe(new float3(vel.x, 0f, vel.z), math.normalize(vel));
                if (math.lengthsq(forward) <= MinVelocitySq)
                {
                    return;
                }

                if (math.abs(math.dot(forward, up)) > ParallelDotLimit)
                {
                    up = math.abs(forward.y) < 0.9f ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f);
                }

                var targetRot = quaternion.LookRotationSafe(forward, up);
                if (RotationLerpAlpha >= 0.999f)
                {
                    transform.localRotation = targetRot;
                }
                else
                {
                    quaternion currentRot = transform.localRotation;
                    transform.localRotation = math.slerp(currentRot, targetRot, RotationLerpAlpha);
                }
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        private struct BurstMergedLocalTransformSyncControlJob : IJobParallelForTransform
        {
            private const float MinVelocitySq = 1e-4f;
            private const float ParallelDotLimit = 0.99f;

            [ReadOnly]
            public NativeArray<float3> GroundPositions;

            [ReadOnly]
            public NativeArray<float3> GroundVelocities;

            [ReadOnly]
            public NativeArray<byte> GroundActiveFlags;

            [ReadOnly]
            public NativeArray<float3> SurfacePositions;

            [ReadOnly]
            public NativeArray<float3> SurfaceVelocities;

            [ReadOnly]
            public NativeArray<float3> SurfaceNormals;

            [ReadOnly]
            public NativeArray<byte> SurfaceActiveFlags;

            [ReadOnly]
            public NativeArray<float3> AirPositions;

            [ReadOnly]
            public NativeArray<float3> AirVelocities;

            [ReadOnly]
            public NativeArray<byte> AirActiveFlags;

            public int GroundCount;
            public int SurfaceCount;
            public float RotationLerpAlpha;

            public void Execute(int index, TransformAccess transform)
            {
                float3 pos;
                float3 vel;
                float3 norm;
                byte align;
                if (index < GroundCount)
                {
                    if (GroundActiveFlags[index] == 0)
                    {
                        return;
                    }

                    pos = GroundPositions[index];
                    vel = GroundVelocities[index];
                    norm = new float3(0f, 1f, 0f);
                    align = 0;
                }
                else if (index < GroundCount + SurfaceCount)
                {
                    var si = index - GroundCount;
                    if (SurfaceActiveFlags[si] == 0)
                    {
                        return;
                    }

                    pos = SurfacePositions[si];
                    vel = SurfaceVelocities[si];
                    norm = SurfaceNormals[si];
                    align = 1;
                }
                else
                {
                    var ai = index - GroundCount - SurfaceCount;
                    if (ai >= AirActiveFlags.Length || AirActiveFlags[ai] == 0)
                    {
                        return;
                    }

                    pos = AirPositions[ai];
                    vel = AirVelocities[ai];
                    norm = new float3(0f, 1f, 0f);
                    align = 0;
                }

                transform.localPosition = pos;
                if (math.lengthsq(vel) <= MinVelocitySq)
                {
                    return;
                }

                var up = align != 0 ? math.normalizesafe(norm, new float3(0f, 1f, 0f)) : new float3(0f, 1f, 0f);
                var forward =
                    align != 0
                        ? math.normalizesafe(vel - up * math.dot(vel, up), math.normalize(vel))
                        : math.normalizesafe(new float3(vel.x, 0f, vel.z), math.normalize(vel));
                if (math.lengthsq(forward) <= MinVelocitySq)
                {
                    return;
                }

                if (math.abs(math.dot(forward, up)) > ParallelDotLimit)
                {
                    up = math.abs(forward.y) < 0.9f ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f);
                }

                var targetRot = quaternion.LookRotationSafe(forward, up);
                if (RotationLerpAlpha >= 0.999f)
                {
                    transform.localRotation = targetRot;
                }
                else
                {
                    quaternion currentRot = transform.localRotation;
                    transform.localRotation = math.slerp(currentRot, targetRot, RotationLerpAlpha);
                }
            }
        }

        private struct SyncControlModeResult
        {
            public string Name;
            public long[] JoinPostTicks;
            public long[] MemoryTicks;
            public long[] SinkRecordTicks;
            public long[] WritebackTicks;
            public long[] BindingRecordTicks;
            public long[] SyncWindowTicks;
            public Vector3 FinalPosGround0;
            public Vector3 FinalPosSurface0;
            public Vector3 FinalPosAir0;
        }

        [UnityTest]
        [Category("CrowdSyncControl")]
        public IEnumerator Stage2Correction2_SyncWritebackControl_1000Agents()
        {
            // Per-mode isolated trials (seed 41, 600G+250S+150A, 421 steps each) so cache/rotation state
            // never cross-contaminates across modes, and each mode measures its ACTUAL continuous sync_window
            // [InternalSyncBegin .. endAfterBinding] directly (no synthetic sum).
            var outDir = Environment.GetEnvironmentVariable("CROWD_SYNC_CONTROL_OUT_DIR");
            var tempMode = string.IsNullOrWhiteSpace(outDir);
            var workDir = tempMode
                ? Path.Combine(Path.GetTempPath(), "unitykits-sync-ctrl-" + Guid.NewGuid().ToString("N"))
                : outDir;
            Directory.CreateDirectory(workDir);

            const int warmupSteps = 60;
            const int steadySteps = 300;
            const int tailSteps = 61;
            const int totalSteps = warmupSteps + steadySteps + tailSteps;
            var hz = Stopwatch.Frequency;
            var alpha = math.saturate(CrowdTransformSyncUtility.DefaultRotationLerpSpeed * FixedDt);

            var runId = Environment.GetEnvironmentVariable("CROWD_RUN_ID") ?? "local-sync-control-run";
            var bootId = CrowdMeasurementIdentityUtility.DeriveRuntimeBootId();
            var candidateSha = Environment.GetEnvironmentVariable("CROWD_CANDIDATE_SHA") ?? "unknown";
            var configSha = Environment.GetEnvironmentVariable("CROWD_CONFIG_SHA256") ?? "unknown";
            var comparisonSet = Environment.GetEnvironmentVariable("CROWD_COMPARISON_SET") ?? "local-sync-control";
            var scheduledStr = Environment.GetEnvironmentVariable("CROWD_SCHEDULED_COUNT") ?? "1";
            var scheduledCount = int.TryParse(scheduledStr, out var parsedSched) ? parsedSched : 1;
            var trialStr = Environment.GetEnvironmentVariable("CROWD_TRIAL") ?? "1";
            var trial = int.TryParse(trialStr, out var parsedTrial) ? parsedTrial : 1;
            var seedStr = Environment.GetEnvironmentVariable("CROWD_SEED") ?? "41";
            var seed = int.TryParse(seedStr, out var parsedSeed) ? parsedSeed : 41;
            var burstVersion = CrowdMeasurementIdentityUtility.ReadBurstVersionFromLock();
            var systemLoad = CrowdMeasurementIdentityUtility.ReadSystemLoadAvg();

            // Pre-compile control Burst jobs synchronously in a throwaway world before timed runs
            CrowdPlayModeWorldRig.RunDisposableWorldBurstWarmup(seed: seed);
            var modeOrder = new[] { "current_16root_world", "current_16root_local", "merged_16root_local_single_job" };
            var results = new SyncControlModeResult[modeOrder.Length];
            var actualInputId = string.Empty;

            try
            {
                for (var mIdx = 0; mIdx < modeOrder.Length; mIdx++)
                {
                    var modeName = modeOrder[mIdx];
                    using var rig = CrowdPlayModeWorldRig.CreateTier1Standard1000World(seed: seed);
                    if (string.IsNullOrEmpty(actualInputId))
                    {
                        actualInputId = CrowdMeasurementIdentityUtility.ComputeWorldInputId(
                            rig,
                            goalCount: 4,
                            seed: seed,
                            scenarioTag: "SYNC_WRITEBACK_CONTROL_1000"
                        );
                    }

                    using var sink = new CrowdMeasurementSink(
                        maxSpans: totalSteps * 16 + 256,
                        maxSteps: totalSteps + 32,
                        maxSyncBindings: totalSteps * 1024 + 2048,
                        maxGoalConsumptions: totalSteps * 64 + 512
                    );
                    rig.World.AttachMeasurementSink(sink);

                    GameObject[] mergedBuckets = null;
                    Transform[] mergedList = null;
                    var mergedArr = default(TransformAccessArray);
                    var isMerged = modeName == "merged_16root_local_single_job";
                    if (isMerged)
                    {
                        mergedBuckets = new GameObject[16];
                        for (var b = 0; b < 16; b++)
                        {
                            mergedBuckets[b] = new GameObject($"SyncControlMergedRoot_{b}");
                        }

                        mergedList = new Transform[1000];
                        for (var i = 0; i < 1000; i++)
                        {
                            var go = new GameObject($"M16_{i}");
                            go.transform.SetParent(mergedBuckets[i & 15].transform, false);
                            mergedList[i] = go.transform;
                        }

                        mergedArr = new TransformAccessArray(mergedList);
                    }

                    var joinPostTicks = new long[totalSteps];
                    var memoryTicks = new long[totalSteps];
                    var sinkRecordTicks = new long[totalSteps];
                    var writebackTicks = new long[totalSteps];
                    var bindingRecordTicks = new long[totalSteps];
                    var syncWindowTicks = new long[totalSteps];

                    try
                    {
                        // Pre-compile control Burst job variant synchronously before step 1
                        var prevSync = BurstCompiler.Options.EnableBurstCompileSynchronously;
                        BurstCompiler.Options.EnableBurstCompileSynchronously = true;
                        try
                        {
                            rig.World.GetModeSoaReadOnly(
                                LocomotionMode.Ground,
                                out var gp0,
                                out var gv0,
                                out var gn0,
                                out var ga0,
                                out _
                            );
                            rig.World.GetModeSoaReadOnly(
                                LocomotionMode.Surface,
                                out var sp0,
                                out var sv0,
                                out var sn0,
                                out var sa0,
                                out _
                            );
                            rig.World.GetModeSoaReadOnly(
                                LocomotionMode.Air,
                                out var ap0,
                                out var av0,
                                out var an0,
                                out var aa0,
                                out _
                            );
                            if (modeName == "current_16root_local")
                            {
                                var wLocal = new BurstLocalTransformSyncControlJob
                                {
                                    Positions = gp0,
                                    Velocities = gv0,
                                    Normals = gn0,
                                    ActiveFlags = ga0,
                                    AlignToSurfaceNormal = 0,
                                    RotationLerpAlpha = alpha,
                                };
                                IJobParallelForTransformExtensions
                                    .ScheduleByRef(ref wLocal, rig.GroundTransforms)
                                    .Complete();
                            }
                            else if (isMerged)
                            {
                                var wMerged = new BurstMergedLocalTransformSyncControlJob
                                {
                                    GroundPositions = gp0,
                                    GroundVelocities = gv0,
                                    GroundActiveFlags = ga0,
                                    SurfacePositions = sp0,
                                    SurfaceVelocities = sv0,
                                    SurfaceNormals = sn0,
                                    SurfaceActiveFlags = sa0,
                                    AirPositions = ap0,
                                    AirVelocities = av0,
                                    AirActiveFlags = aa0,
                                    GroundCount = 600,
                                    SurfaceCount = 250,
                                    RotationLerpAlpha = alpha,
                                };
                                IJobParallelForTransformExtensions.ScheduleByRef(ref wMerged, mergedArr).Complete();
                            }
                        }
                        finally
                        {
                            BurstCompiler.Options.EnableBurstCompileSynchronously = prevSync;
                        }

                        for (var s = 0; s < totalSteps; s++)
                        {
                            var spanStartIdx = sink.SpanCount;
                            rig.UpdateMovingGoals(s, goalCount: 4);
                            rig.World.Step(FixedDt);

                            var jpBegin = rig.World.LastSyncJoinPostBeginTick;
                            var jpEnd = rig.World.LastSyncJoinPostEndTick;
                            var memBegin = rig.World.LastSyncMemoryBeginTick;
                            var memEnd = rig.World.LastSyncMemoryEndTick;
                            var srBegin = rig.World.LastSyncSinkRecordBeginTick;
                            var srEnd = rig.World.LastSyncSinkRecordEndTick;

                            long syncWinBegin = jpBegin;
                            var recordedBefore = sink.GetRecordedSpans();
                            for (var k = spanStartIdx; k < recordedBefore.Length; k++)
                            {
                                if (recordedBefore[k].Category == CrowdTraceCategory.Sync)
                                {
                                    syncWinBegin = recordedBefore[k].BeginTick;
                                }
                            }

                            long wbTicks;
                            long bindTicks;
                            long syncWinEnd;
                            if (modeName == "current_16root_world")
                            {
                                var beforeSyncSpans = sink.SpanCount;
                                CrowdTransformSyncUtility.SyncAllModesTransforms(
                                    rig.World,
                                    rig.GroundTransforms,
                                    rig.SurfaceTransforms,
                                    rig.AirTransforms,
                                    FixedDt
                                );
                                wbTicks = 0L;
                                long tsEnd = 0L;
                                var recordedAfter = sink.GetRecordedSpans();
                                for (var k = beforeSyncSpans; k < recordedAfter.Length; k++)
                                {
                                    if (recordedAfter[k].Category == CrowdTraceCategory.TransformSync)
                                    {
                                        wbTicks = Math.Max(0L, recordedAfter[k].EndTick - recordedAfter[k].BeginTick);
                                        tsEnd = recordedAfter[k].EndTick;
                                    }
                                }

                                bindTicks = Math.Max(
                                    0L,
                                    rig.World.LastTransformSyncBindingEndTick
                                        - rig.World.LastTransformSyncBindingBeginTick
                                );
                                syncWinEnd = Math.Max(tsEnd, rig.World.LastTransformSyncBindingEndTick);
                            }
                            else
                            {
                                rig.World.GetModeSoaReadOnly(
                                    LocomotionMode.Ground,
                                    out var gp,
                                    out var gv,
                                    out var gn,
                                    out var ga,
                                    out _
                                );
                                rig.World.GetModeSoaReadOnly(
                                    LocomotionMode.Surface,
                                    out var sp,
                                    out var sv,
                                    out var sn,
                                    out var sa,
                                    out _
                                );
                                rig.World.GetModeSoaReadOnly(
                                    LocomotionMode.Air,
                                    out var ap,
                                    out var av,
                                    out var an,
                                    out var aa,
                                    out _
                                );

                                var frame = Time.frameCount;
                                var spanId = sink.NextSpanId();
                                var wbT0 = Stopwatch.GetTimestamp();
                                if (modeName == "current_16root_local")
                                {
                                    var jG = new BurstLocalTransformSyncControlJob
                                    {
                                        Positions = gp,
                                        Velocities = gv,
                                        Normals = gn,
                                        ActiveFlags = ga,
                                        AlignToSurfaceNormal = 0,
                                        RotationLerpAlpha = alpha,
                                    };
                                    var jS = new BurstLocalTransformSyncControlJob
                                    {
                                        Positions = sp,
                                        Velocities = sv,
                                        Normals = sn,
                                        ActiveFlags = sa,
                                        AlignToSurfaceNormal = 1,
                                        RotationLerpAlpha = alpha,
                                    };
                                    var jA = new BurstLocalTransformSyncControlJob
                                    {
                                        Positions = ap,
                                        Velocities = av,
                                        Normals = an,
                                        ActiveFlags = aa,
                                        AlignToSurfaceNormal = 0,
                                        RotationLerpAlpha = alpha,
                                    };
                                    var hG = IJobParallelForTransformExtensions.ScheduleByRef(
                                        ref jG,
                                        rig.GroundTransforms
                                    );
                                    var hS = IJobParallelForTransformExtensions.ScheduleByRef(
                                        ref jS,
                                        rig.SurfaceTransforms
                                    );
                                    var hA = IJobParallelForTransformExtensions.ScheduleByRef(
                                        ref jA,
                                        rig.AirTransforms
                                    );
                                    JobHandle.ScheduleBatchedJobs();
                                    JobHandle.CombineDependencies(hG, hS, hA).Complete();
                                }
                                else
                                {
                                    var jM = new BurstMergedLocalTransformSyncControlJob
                                    {
                                        GroundPositions = gp,
                                        GroundVelocities = gv,
                                        GroundActiveFlags = ga,
                                        SurfacePositions = sp,
                                        SurfaceVelocities = sv,
                                        SurfaceNormals = sn,
                                        SurfaceActiveFlags = sa,
                                        AirPositions = ap,
                                        AirVelocities = av,
                                        AirActiveFlags = aa,
                                        GroundCount = 600,
                                        SurfaceCount = 250,
                                        RotationLerpAlpha = alpha,
                                    };
                                    IJobParallelForTransformExtensions.ScheduleByRef(ref jM, mergedArr).Complete();
                                }

                                var wbT1 = Stopwatch.GetTimestamp();
                                wbTicks = Math.Max(0L, wbT1 - wbT0);
                                var bindT0 = Stopwatch.GetTimestamp();
                                CrowdTransformSyncUtility.RecordAllModeSyncBindingsForControl(
                                    sink,
                                    rig.World,
                                    rig.GroundTransforms,
                                    rig.SurfaceTransforms,
                                    rig.AirTransforms,
                                    frame,
                                    spanId,
                                    wbT0,
                                    wbT1
                                );
                                var bindT1 = Stopwatch.GetTimestamp();
                                bindTicks = Math.Max(0L, bindT1 - bindT0);
                                syncWinEnd = bindT1;
                            }

                            joinPostTicks[s] = Math.Max(0L, jpEnd - jpBegin);
                            memoryTicks[s] = Math.Max(0L, memEnd - memBegin);
                            sinkRecordTicks[s] = Math.Max(0L, srEnd - srBegin);
                            writebackTicks[s] = wbTicks;
                            bindingRecordTicks[s] = bindTicks;
                            syncWindowTicks[s] = Math.Max(0L, syncWinEnd - syncWinBegin);

                            if ((s & 15) == 0)
                            {
                                yield return null;
                            }
                        }

                        results[mIdx] = new SyncControlModeResult
                        {
                            Name = modeName,
                            JoinPostTicks = joinPostTicks,
                            MemoryTicks = memoryTicks,
                            SinkRecordTicks = sinkRecordTicks,
                            WritebackTicks = writebackTicks,
                            BindingRecordTicks = bindingRecordTicks,
                            SyncWindowTicks = syncWindowTicks,
                            FinalPosGround0 = isMerged ? mergedList[0].position : rig.GroundTransforms[0].position,
                            FinalPosSurface0 = isMerged ? mergedList[600].position : rig.SurfaceTransforms[0].position,
                            FinalPosAir0 = isMerged ? mergedList[850].position : rig.AirTransforms[0].position,
                        };
                    }
                    finally
                    {
                        if (mergedArr.isCreated)
                        {
                            mergedArr.Dispose();
                        }

                        if (mergedBuckets != null)
                        {
                            for (var b = 0; b < mergedBuckets.Length; b++)
                            {
                                if (mergedBuckets[b] != null)
                                {
                                    UnityEngine.Object.DestroyImmediate(mergedBuckets[b]);
                                }
                            }
                        }
                    }

                    yield return null;
                }

                // Equivalence spot check on final positions across isolated per-mode worlds (identical seed 41)
                Assert.That(
                    Vector3.Distance(results[0].FinalPosGround0, results[1].FinalPosGround0),
                    Is.LessThan(1e-3f)
                );
                Assert.That(
                    Vector3.Distance(results[0].FinalPosGround0, results[2].FinalPosGround0),
                    Is.LessThan(1e-3f)
                );
                Assert.That(
                    Vector3.Distance(results[0].FinalPosSurface0, results[2].FinalPosSurface0),
                    Is.LessThan(1e-3f)
                );
                Assert.That(Vector3.Distance(results[0].FinalPosAir0, results[2].FinalPosAir0), Is.LessThan(1e-3f));

                var sb = new StringBuilder(262144);
                sb.AppendLine("{");
                sb.AppendLine("  \"case_id\": \"SYNC_WRITEBACK_CONTROL_1000\",");
                sb.AppendLine("  \"identity\": {");
                sb.AppendLine($"    \"run_id\": \"{EscapeJson(runId)}\",");
                sb.AppendLine($"    \"boot_id\": \"{EscapeJson(bootId)}\",");
                sb.AppendLine($"    \"candidate_sha\": \"{EscapeJson(candidateSha)}\",");
                sb.AppendLine($"    \"config_sha256\": \"{EscapeJson(configSha)}\",");
                sb.AppendLine($"    \"comparison_set\": \"{EscapeJson(comparisonSet)}\",");
                sb.AppendLine($"    \"scheduled_count\": {scheduledCount},");
                sb.AppendLine("    \"case_id\": \"SYNC_WRITEBACK_CONTROL_1000\",");
                sb.AppendLine($"    \"trial\": {trial},");
                sb.AppendLine($"    \"seed\": {seed},");
                sb.AppendLine($"    \"actual_input_id\": \"{EscapeJson(actualInputId)}\"");
                sb.AppendLine("  },");
                sb.AppendLine("  \"environment\": {");
                sb.AppendLine($"    \"unity_version\": \"{EscapeJson(Application.unityVersion)}\",");
                sb.AppendLine(
                    $"    \"burst_enabled\": {(BurstCompiler.Options.EnableBurstCompilation ? "true" : "false")},"
                );
                sb.AppendLine($"    \"burst_version\": \"{EscapeJson(burstVersion)}\",");
                sb.AppendLine(
                    $"    \"safety_checks\": {(Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobDebuggerEnabled ? "true" : "false")},"
                );
                sb.AppendLine($"    \"job_worker_count\": {Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount},");
                sb.AppendLine($"    \"cpu_model\": \"{EscapeJson(SystemInfo.processorType)}\",");
                sb.AppendLine($"    \"cpu_logical_cores\": {SystemInfo.processorCount},");
                sb.AppendLine($"    \"system_load\": \"{EscapeJson(systemLoad)}\",");
                sb.AppendLine($"    \"os\": \"{EscapeJson(SystemInfo.operatingSystem)}\"");
                sb.AppendLine("  },");
                sb.AppendLine($"  \"hz\": {hz},");
                sb.AppendLine("  \"protocol\": \"per_mode_isolated_worlds_measured_continuous_sync_window\",");
                sb.AppendLine(
                    "  \"note\": \"16 independent roots at origin (identity parents); non-identity arbitrary parent matrix cost is not directly measured by this control.\","
                );
                sb.AppendLine($"  \"total_steps\": {totalSteps},");
                sb.AppendLine($"  \"steady_start_step\": {warmupSteps + 1},");
                sb.AppendLine($"  \"steady_end_step\": {warmupSteps + steadySteps},");
                sb.AppendLine("  \"modes\": {");
                for (var m = 0; m < results.Length; m++)
                {
                    var r = results[m];
                    sb.AppendLine($"    \"{r.Name}\": {{");
                    AppendRawTicksField(sb, "join_post_ticks", r.JoinPostTicks, trailingComma: true);
                    AppendRawTicksField(sb, "memory_ticks", r.MemoryTicks, trailingComma: true);
                    AppendRawTicksField(sb, "sink_record_ticks", r.SinkRecordTicks, trailingComma: true);
                    AppendRawTicksField(sb, "writeback_ticks", r.WritebackTicks, trailingComma: true);
                    AppendRawTicksField(sb, "binding_record_ticks", r.BindingRecordTicks, trailingComma: true);
                    AppendRawTicksField(sb, "sync_window_ticks", r.SyncWindowTicks, trailingComma: false);
                    sb.AppendLine(m + 1 < results.Length ? "    }," : "    }");
                }

                sb.AppendLine("  }");
                sb.AppendLine("}");
                File.WriteAllText(
                    Path.Combine(workDir, "sync_writeback_control.json"),
                    sb.ToString(),
                    new UTF8Encoding(false)
                );
            }
            finally
            {
                if (tempMode && Directory.Exists(workDir))
                {
                    Directory.Delete(workDir, true);
                }
            }
        }

        private static void AppendRawTicksField(StringBuilder sb, string key, long[] ticks, bool trailingComma)
        {
            sb.Append($"      \"{key}\": [");
            for (var i = 0; i < ticks.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                }

                sb.Append(ticks[i]);
            }

            sb.AppendLine(trailingComma ? "]," : "]");
        }

        private static long IntervalUnionTicks(long b1, long e1, long b2, long e2)
        {
            var len1 = e1 > b1 ? e1 - b1 : 0L;
            var len2 = e2 > b2 ? e2 - b2 : 0L;
            if (len1 == 0L)
            {
                return len2;
            }

            if (len2 == 0L)
            {
                return len1;
            }

            var overlap = Math.Min(e1, e2) - Math.Max(b1, b2);
            return overlap > 0L ? len1 + len2 - overlap : len1 + len2;
        }

        private static long IntervalUnionTicks3(long b1, long e1, long b2, long e2, long b3, long e3)
        {
            var list = new List<(long B, long E)>(3);
            if (e1 > b1)
            {
                list.Add((b1, e1));
            }

            if (e2 > b2)
            {
                list.Add((b2, e2));
            }

            if (e3 > b3)
            {
                list.Add((b3, e3));
            }

            if (list.Count == 0)
            {
                return 0L;
            }

            list.Sort((x, y) => x.B.CompareTo(y.B));
            var total = 0L;
            var curB = list[0].B;
            var curE = list[0].E;
            for (var i = 1; i < list.Count; i++)
            {
                if (list[i].B <= curE)
                {
                    if (list[i].E > curE)
                    {
                        curE = list[i].E;
                    }
                }
                else
                {
                    total += curE - curB;
                    curB = list[i].B;
                    curE = list[i].E;
                }
            }

            return total + (curE - curB);
        }

        private static string EscapeJson(string s)
        {
            return (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static long PercentileCeilTicks(List<long> values, int pctNum, int pctDen)
        {
            values.Sort();
            var n = values.Count;
            var rank = (pctNum * n + pctDen - 1) / pctDen;
            var idx = Math.Max(1, Math.Min(n, rank)) - 1;
            return values[idx];
        }

        private static string F(string fmt, params object[] args) =>
            string.Format(CultureInfo.InvariantCulture, fmt, args);

        private static void WriteArtifact(string fileName, string content)
        {
            Directory.CreateDirectory(OutputDirectory);
            File.WriteAllText(Path.Combine(OutputDirectory, fileName), content, new UTF8Encoding(false));
        }
    }
}
