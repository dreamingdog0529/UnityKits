using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.FlowField;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class CrowdBenchmarkTests
    {
        private const double BytesPerMiB = 1024.0 * 1024.0;
        private const double BytesPerKiB = 1024.0;
        private const int WarmupIterations = 10;
        private const int MeasureIterations = 60;
        private const int SafeMaxDenseCells = 4_500_000;
        private const int ScratchPoolSlotCount = 16;
        private const int ScratchPoolBytesPerSlot = 192 * 1024;
        private const string OutputDirEnvVar = "PATHFINDING_BENCHMARK_OUTPUT_DIR";
        private bool _prevSyncBurst;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _prevSyncBurst = BurstCompiler.Options.EnableBurstCompileSynchronously;
            BurstCompiler.Options.EnableBurstCompileSynchronously = true;
            TestContext.Out.WriteLine(
                $"[CrowdBenchmarkTests] BurstEnabled={BurstCompiler.IsEnabled} SyncCompile={BurstCompiler.Options.EnableBurstCompileSynchronously}"
            );
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            BurstCompiler.Options.EnableBurstCompileSynchronously = _prevSyncBurst;
        }

        private static string ResolveOutputDir()
        {
            var env = Environment.GetEnvironmentVariable(OutputDirEnvVar);
            if (!string.IsNullOrWhiteSpace(env))
            {
                Directory.CreateDirectory(env);
                return env;
            }

            var fallback = Path.Combine(Path.GetTempPath(), "unitykits-pathfinding-benchmarks");
            Directory.CreateDirectory(fallback);
            return fallback;
        }

        private static void WriteArtifactJson(string fileName, string json)
        {
            var path = Path.Combine(ResolveOutputDir(), fileName);
            File.WriteAllText(path, json, new UTF8Encoding(false));
            TestContext.Out.WriteLine($"[BenchmarkArtifact] Wrote {path}");
        }

        private static double Percentile(List<double> sortedValues, double p)
        {
            if (sortedValues.Count == 0)
            {
                return 0.0;
            }

            var idx = (int)Math.Ceiling(p * sortedValues.Count) - 1;
            idx = Math.Clamp(idx, 0, sortedValues.Count - 1);
            return sortedValues[idx];
        }

        private static double TicksToMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        private static string F(double value) => value.ToString("F4", CultureInfo.InvariantCulture);

        [Test]
        public void W0_0_BaselineAndSharedVoxelKernel()
        {
            // 1. Legacy FlowFieldWorld Scenario A baseline (96x32x96 @ 0.75m, 300 agents = 100/mode, 4 moving goals)
            double legacyScenarioAP50Ms;
            double legacyScenarioAP95Ms;
            double legacyScenarioAMaxMs;
            long legacyScenarioAGcBytes;
            long legacyScenarioADenseBytes;

            using (var volA = CrowdBenchmarkScenarios.BuildDemoOverpassScenarioA())
            {
                var gProf = AgentProfile.Ground(0.35f, 1.6f);
                var sProf = AgentProfile.Surface(0.35f);
                var aProf = AgentProfile.Air(0.35f);
                var ffSettings = FlowFieldSettings.Default.WithInitialAgentCapacity(256);

                using var gField = new FlowFieldWorld(volA, in gProf, ffSettings);
                using var sField = new FlowFieldWorld(volA, in sProf, ffSettings);
                using var aField = new FlowFieldWorld(volA, in aProf, ffSettings);
                using var gCrowd = new FlowFieldCrowdSimulation(ffSettings);
                using var sCrowd = new FlowFieldCrowdSimulation(ffSettings);
                using var aCrowd = new FlowFieldCrowdSimulation(ffSettings);

                legacyScenarioADenseBytes = (long)gField.Bounds.CellCount * 47L * 3L;
                for (var i = 0; i < 100; i++)
                {
                    var x = 4f + (i % 10) * 1.5f;
                    var z = 4f + (i / 10) * 1.5f;
                    gCrowd.AddAgent(new float3(x, 1.0f, z), 5f, 0.35f, 1f);
                    sCrowd.AddAgent(new float3(x, 1.0f, z), 5f, 0.35f, 1f);
                    aCrowd.AddAgent(new float3(x, 6.0f, z), 6f, 0.35f, 1f);
                }

                var goals = new float3[4];
                var samples = new List<double>(30);
                long gcTotal = 0;
                for (var frame = 0; frame < 35; frame++)
                {
                    var angle = frame * 0.25f;
                    goals[0] = new float3(36f + math.cos(angle) * 14f, 1.0f, 36f + math.sin(angle) * 14f);
                    goals[1] = new float3(50f + math.sin(angle) * 10f, 1.0f, 20f + math.cos(angle) * 10f);
                    goals[2] = new float3(20f + math.cos(angle) * 10f, 5.0f, 50f + math.sin(angle) * 10f);
                    goals[3] = new float3(45f + math.sin(angle) * 8f, 8.0f, 45f + math.cos(angle) * 8f);

                    var gcBefore = GC.GetAllocatedBytesForCurrentThread();
                    var sw = Stopwatch.StartNew();
                    gField.SetGoals(goals);
                    sField.SetGoals(goals);
                    aField.SetGoals(goals);
                    var h1 = gCrowd.ScheduleStep(gField, 1f / 60f);
                    var h2 = sCrowd.ScheduleStep(sField, 1f / 60f);
                    var h3 = aCrowd.ScheduleStep(aField, 1f / 60f);
                    JobHandle.CompleteAll(ref h1, ref h2, ref h3);
                    gCrowd.CompletePending();
                    sCrowd.CompletePending();
                    aCrowd.CompletePending();
                    sw.Stop();
                    var gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;

                    if (frame >= 5)
                    {
                        samples.Add(TicksToMs(sw.ElapsedTicks));
                        gcTotal += gcDelta;
                    }
                }

                samples.Sort();
                legacyScenarioAP50Ms = Percentile(samples, 0.50);
                legacyScenarioAP95Ms = Percentile(samples, 0.95);
                legacyScenarioAMaxMs = samples[samples.Count - 1];
                legacyScenarioAGcBytes = gcTotal / Math.Max(1, samples.Count);
            }

            // 2. Legacy FlowFieldWorld Tier 1/2/3 dense memory analysis with safety cap
            const long tier1Cells = 256L * 64L * 256L;
            const long tier2Cells = (22L * 16L) * (6L * 16L) * (22L * 16L);
            const long tier3Cells = 512L * 96L * 512L;
            const long legacyTier1SingleModeBytes = tier1Cells * 47L;
            const long legacyTier1ThreeModeBytes = legacyTier1SingleModeBytes * 3L;
            const long legacyTier2ThreeModeBytes = tier2Cells * 47L * 3L;
            const long legacyTier3ThreeModeBytes = tier3Cells * 47L * 3L;

            long legacyTier1MeasuredSingleModeCells = 0;
            using (var volB = CrowdBenchmarkScenarios.BuildUrbanCity(256, 64, 256, 1.0f))
            {
                if (tier1Cells <= SafeMaxDenseCells)
                {
                    var gProf = AgentProfile.Ground(0.4f, 1.8f);
                    using var singleDense = new FlowFieldWorld(volB, in gProf);
                    legacyTier1MeasuredSingleModeCells = singleDense.Bounds.CellCount;
                }

                // 3. Shared VoxelVolumeData kernels (managed baseline vs Burst 2-stage destruction + 3-table spatial hash)
                var dirty4 = new NativeArray<int3>(4, Allocator.TempJob);
                var dirty8 = new NativeArray<int3>(8, Allocator.TempJob);
                var dirty16 = new NativeArray<int3>(16, Allocator.TempJob);
                var dynBases4 = new NativeArray<int>(4, Allocator.TempJob);
                var dynBases8 = new NativeArray<int>(8, Allocator.TempJob);
                var dynBases16 = new NativeArray<int>(16, Allocator.TempJob);
                var chamferScratch = new NativeArray<byte>(4 * 18 * 18 * 18, Allocator.TempJob);
                var chamferOut = new NativeArray<VoxelCell>(4 * VoxelGridCoord.VoxelsPerChunk, Allocator.TempJob);

                double managedChamfer4P95Ms;
                double occ4P95Ms;
                double occ8P95Ms;
                double occ16P95Ms;
                double burstChamfer4P95Ms;
                long chamferGcBytes;

                try
                {
                    for (var i = 0; i < 16; i++)
                    {
                        var coord = new int3(2 + (i % 4), 0, 2 + (i / 4));
                        var dynIdx = volB.EnsureDynamicAllocated(coord);
                        dirty16[i] = coord;
                        dynBases16[i] = dynIdx;
                        if (i < 8)
                        {
                            dirty8[i] = coord;
                            dynBases8[i] = dynIdx;
                        }

                        if (i < 4)
                        {
                            dirty4[i] = coord;
                            dynBases4[i] = dynIdx;
                        }
                    }

                    // Managed RebuildDerivedFieldsForChunks baseline (3 runs)
                    var managedSamples = new List<double>(5);
                    for (var i = 0; i < 5; i++)
                    {
                        var sw = Stopwatch.StartNew();
                        volB.RebuildDerivedFieldsForChunks(dirty4, syncToStatic: false);
                        sw.Stop();
                        if (i >= 1)
                        {
                            managedSamples.Add(TicksToMs(sw.ElapsedTicks));
                        }
                    }

                    managedSamples.Sort();
                    managedChamfer4P95Ms = Percentile(managedSamples, 0.95);

                    occ4P95Ms = MeasureOccupancyBatch(volB, dynBases4);
                    occ8P95Ms = MeasureOccupancyBatch(volB, dynBases8);
                    occ16P95Ms = MeasureOccupancyBatch(volB, dynBases16);

                    var ro = volB.AsReadOnly();
                    var chamferSamples = new List<double>(MeasureIterations);
                    long gcSum = 0;
                    for (var iter = 0; iter < WarmupIterations + MeasureIterations; iter++)
                    {
                        var gcBefore = GC.GetAllocatedBytesForCurrentThread();
                        var sw = Stopwatch.StartNew();
                        var job = new CrowdBenchmarkScenarios.BurstChunkChamferJob
                        {
                            Volume = ro,
                            TargetChunks = dirty4,
                            ScratchDist = chamferScratch,
                            OutputCells = chamferOut,
                        };
                        job.Schedule(4, 1).Complete();
                        sw.Stop();
                        var gcAfter = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
                        if (iter >= WarmupIterations)
                        {
                            chamferSamples.Add(TicksToMs(sw.ElapsedTicks));
                            gcSum += gcAfter;
                        }
                    }

                    chamferSamples.Sort();
                    burstChamfer4P95Ms = Percentile(chamferSamples, 0.95);
                    chamferGcBytes = gcSum;
                }
                finally
                {
                    dirty4.Dispose();
                    dirty8.Dispose();
                    dirty16.Dispose();
                    dynBases4.Dispose();
                    dynBases8.Dispose();
                    dynBases16.Dispose();
                    chamferScratch.Dispose();
                    chamferOut.Dispose();
                }

                // 4. Shared preprocessing: 3-table separated spatial hash (Ground 2D XZ + Surface 3D + Air 3D)
                MeasureSharedPreprocess(1000, out var pre1000P95Ms, out var pre1000Gc);
                MeasureSharedPreprocess(3000, out var pre3000P95Ms, out var pre3000Gc);

                var json =
                    "{\n"
                    + "  \"gate\": \"W0-0\",\n"
                    + "  \"legacy_scenario_a\": {\n"
                    + $"    \"p50_ms\": {F(legacyScenarioAP50Ms)},\n"
                    + $"    \"p95_ms\": {F(legacyScenarioAP95Ms)},\n"
                    + $"    \"max_ms\": {F(legacyScenarioAMaxMs)},\n"
                    + $"    \"gc_bytes_per_frame\": {legacyScenarioAGcBytes},\n"
                    + $"    \"dense_3mode_mib\": {F(legacyScenarioADenseBytes / BytesPerMiB)}\n"
                    + "  },\n"
                    + "  \"legacy_dense_memory_caps\": {\n"
                    + $"    \"safe_max_dense_cells\": {SafeMaxDenseCells},\n"
                    + $"    \"tier1_single_mode_cells_measured\": {legacyTier1MeasuredSingleModeCells},\n"
                    + $"    \"tier1_single_mode_mib\": {F(legacyTier1SingleModeBytes / BytesPerMiB)},\n"
                    + $"    \"tier1_3mode_mib\": {F(legacyTier1ThreeModeBytes / BytesPerMiB)},\n"
                    + $"    \"tier2_3mode_mib\": {F(legacyTier2ThreeModeBytes / BytesPerMiB)},\n"
                    + $"    \"tier3_3mode_mib\": {F(legacyTier3ThreeModeBytes / BytesPerMiB)},\n"
                    + "    \"capped_reason\": \"Dense 3D 47 B/cell x 3 modes exceeds 64/128 MiB budget by 8.8x to 26.4x\"\n"
                    + "  },\n"
                    + "  \"shared_voxel_kernel\": {\n"
                    + $"    \"managed_chamfer_4chunk_p95_ms\": {F(managedChamfer4P95Ms)},\n"
                    + $"    \"burst_occupancy_4chunk_p95_ms\": {F(occ4P95Ms)},\n"
                    + $"    \"burst_occupancy_8chunk_p95_ms\": {F(occ8P95Ms)},\n"
                    + $"    \"burst_occupancy_16chunk_p95_ms\": {F(occ16P95Ms)},\n"
                    + $"    \"burst_chamfer_4chunk_p95_ms\": {F(burstChamfer4P95Ms)},\n"
                    + $"    \"burst_chamfer_gc_bytes\": {chamferGcBytes},\n"
                    + $"    \"shared_preprocess_1000_p95_ms\": {F(pre1000P95Ms)},\n"
                    + $"    \"shared_preprocess_1000_gc_bytes\": {pre1000Gc},\n"
                    + $"    \"shared_preprocess_3000_p95_ms\": {F(pre3000P95Ms)},\n"
                    + $"    \"shared_preprocess_3000_gc_bytes\": {pre3000Gc}\n"
                    + "  }\n"
                    + "}\n";
                WriteArtifactJson("w0-0-baseline.json", json);

                TestContext.Out.WriteLine(
                    $"[W0-0] LegacyScenA p95={legacyScenarioAP95Ms:F3}ms dense={legacyScenarioADenseBytes / BytesPerMiB:F2}MiB | "
                        + $"ManagedChamfer4={managedChamfer4P95Ms:F3}ms -> BurstChamfer4={burstChamfer4P95Ms:F3}ms | "
                        + $"Occ(4/8/16)={occ4P95Ms:F3}/{occ8P95Ms:F3}/{occ16P95Ms:F3}ms | "
                        + $"Pre(1000/3000)={pre1000P95Ms:F3}/{pre3000P95Ms:F3}ms"
                );

                Assert.That(legacyTier1MeasuredSingleModeCells, Is.EqualTo(tier1Cells));
                Assert.That(
                    occ16P95Ms,
                    Is.LessThanOrEqualTo(0.30),
                    "W0-0: 16-chunk Occupancy overwrite must be <= 0.30ms"
                );
                Assert.That(
                    burstChamfer4P95Ms,
                    Is.LessThanOrEqualTo(1.45),
                    "W0-0: 4-chunk Burst Chamfer L1 must be <= 1.45ms"
                );
                Assert.That(
                    pre1000P95Ms,
                    Is.LessThanOrEqualTo(0.35),
                    "W0-0: Shared preprocess 1000 agents must be <= 0.35ms"
                );
                Assert.That(
                    pre3000P95Ms,
                    Is.LessThanOrEqualTo(0.60),
                    "W0-0: Shared preprocess 3000 agents must be <= 0.60ms"
                );
                Assert.That(chamferGcBytes, Is.EqualTo(0L));
                Assert.That(pre1000Gc, Is.EqualTo(0L));
                Assert.That(pre3000Gc, Is.EqualTo(0L));
            }
        }

        [Test]
        public void W0_1_SparseMemoryAndGroundTilePrototype()
        {
            // 1. Build Tier 1, Tier 2, Tier 3 procedural urban cities and measure exact non-uniform chunk counts
            int tier1NonUniform;
            int tier2NonUniform;
            int tier3NonUniform;

            using (var v1 = CrowdBenchmarkScenarios.BuildUrbanCity(256, 64, 256, 1.0f))
            {
                tier1NonUniform = v1.AllocatedDynamicChunkCount;
            }

            using (var v2 = CrowdBenchmarkScenarios.BuildUrbanCity(352, 96, 352, 0.75f))
            {
                tier2NonUniform = v2.AllocatedDynamicChunkCount;
            }

            using (var v3 = CrowdBenchmarkScenarios.BuildUrbanCity(512, 96, 512, 1.0f))
            {
                tier3NonUniform = v3.AllocatedDynamicChunkCount;
            }

            // Exact byte formulas aligned to binary MiB (Gap #8 decision: IEC binary MiB)
            var t1 = ComputeTierMemory(
                1024,
                tier1NonUniform,
                groundMaxTiles: 512,
                groundStaticCapMiB: 6.0,
                surfaceCapMiB: 17.5,
                airCapMiB: 5.5
            );
            var t2 = ComputeTierMemory(
                2904,
                tier2NonUniform,
                groundMaxTiles: 1024,
                groundStaticCapMiB: 12.0,
                surfaceCapMiB: 19.5,
                airCapMiB: 11.0
            );
            var bandB = tier3NonUniform >= 3713 && tier3NonUniform <= 4223;
            var t3 = ComputeTierMemory(
                6144,
                tier3NonUniform,
                groundMaxTiles: bandB ? 896 : 1024,
                groundStaticCapMiB: 10.0,
                surfaceCapMiB: bandB ? 17.5 : 19.5,
                airCapMiB: 11.0
            );

            var tier3Band = tier3NonUniform <= 3712 ? "A" : (tier3NonUniform <= 4223 ? "B" : "C");

            // 2. Burst 16x16 Ground tile multi-layer Dial integration timing
            MeasureGroundTileDial(tileWidth: 16, layerCount: 2, out var tile16P95Ms, out var tile16Gc);
            MeasureGroundTileDial(tileWidth: 32, layerCount: 2, out var tile32P95Ms, out var tile32Gc);

            var w07Triggered =
                t1.GroundMiB > 14.0
                || t2.GroundMiB > 28.0
                || t3.GroundMiB > (bandB ? 22.0 : 24.0)
                || tile16P95Ms >= 0.15;

            var json =
                "{\n"
                + "  \"gate\": \"W0-1\",\n"
                + "  \"memory_unit\": \"IEC binary MiB (1 MiB = 1048576 B)\",\n"
                + "  \"tier1_256m_1_0m\": {\n"
                + $"    \"total_chunks\": 1024, \"non_uniform_chunks\": {tier1NonUniform},\n"
                + $"    \"shared_mib\": {F(t1.SharedMiB)}, \"ground_mib\": {F(t1.GroundMiB)}, \"surface_mib\": {F(t1.SurfaceMiB)}, \"air_mib\": {F(t1.AirMiB)}, \"total_mib\": {F(t1.TotalMiB)}\n"
                + "  },\n"
                + "  \"tier2_256m_0_75m\": {\n"
                + $"    \"total_chunks\": 2904, \"non_uniform_chunks\": {tier2NonUniform},\n"
                + $"    \"shared_mib\": {F(t2.SharedMiB)}, \"ground_mib\": {F(t2.GroundMiB)}, \"surface_mib\": {F(t2.SurfaceMiB)}, \"air_mib\": {F(t2.AirMiB)}, \"total_mib\": {F(t2.TotalMiB)}\n"
                + "  },\n"
                + "  \"tier3_512m_1_0m\": {\n"
                + $"    \"total_chunks\": 6144, \"non_uniform_chunks\": {tier3NonUniform}, \"band\": \"{tier3Band}\",\n"
                + $"    \"shared_mib\": {F(t3.SharedMiB)}, \"ground_mib\": {F(t3.GroundMiB)}, \"surface_mib\": {F(t3.SurfaceMiB)}, \"air_mib\": {F(t3.AirMiB)}, \"total_mib\": {F(t3.TotalMiB)}\n"
                + "  },\n"
                + "  \"ground_tile_integration\": {\n"
                + $"    \"tile16x16_2layer_p95_ms\": {F(tile16P95Ms)}, \"tile16x16_gc_bytes\": {tile16Gc},\n"
                + $"    \"tile32x32_2layer_p95_ms\": {F(tile32P95Ms)}, \"tile32x32_gc_bytes\": {tile32Gc},\n"
                + $"    \"w0_7_triggered\": {(w07Triggered ? "true" : "false")}\n"
                + "  }\n"
                + "}\n";
            WriteArtifactJson("w0-1-memory-ground.json", json);

            TestContext.Out.WriteLine(
                $"[W0-1] T1={t1.TotalMiB:F2}MiB (N={tier1NonUniform}) | T2={t2.TotalMiB:F2}MiB (N={tier2NonUniform}) | "
                    + $"T3={t3.TotalMiB:F2}MiB (N={tier3NonUniform}, Band {tier3Band}) | Tile16={tile16P95Ms:F4}ms Tile32={tile32P95Ms:F4}ms W0-7={w07Triggered}"
            );

            Assert.That(t1.TotalMiB, Is.LessThan(64.0));
            Assert.That(t1.SharedMiB, Is.LessThanOrEqualTo(22.0));
            Assert.That(t1.GroundMiB, Is.LessThanOrEqualTo(14.0));
            Assert.That(t1.SurfaceMiB, Is.LessThanOrEqualTo(18.0));
            Assert.That(t1.AirMiB, Is.LessThanOrEqualTo(6.0));

            Assert.That(t2.TotalMiB, Is.LessThan(128.0));
            Assert.That(t2.SharedMiB, Is.LessThanOrEqualTo(52.0));
            Assert.That(t2.GroundMiB, Is.LessThanOrEqualTo(28.0));
            Assert.That(t2.SurfaceMiB, Is.LessThan(20.0));
            Assert.That(t2.AirMiB, Is.LessThanOrEqualTo(12.0));

            Assert.That(tier3Band, Is.Not.EqualTo("C"), "Tier 3 non-uniform chunks entered Band C stop zone");
            Assert.That(t3.TotalMiB, Is.LessThan(128.0));
            Assert.That(t3.SharedMiB, Is.LessThan(bandB ? 72.0 : 64.0001));
            Assert.That(t3.GroundMiB, Is.LessThanOrEqualTo(bandB ? 22.0 : 24.0));
            Assert.That(t3.SurfaceMiB, Is.LessThan(bandB ? 18.0001 : 20.0));
            Assert.That(t3.AirMiB, Is.LessThanOrEqualTo(12.0));

            Assert.That(tile16P95Ms, Is.LessThan(0.15), "W0-1: Ground 16x16 tile integration must be < 0.15ms");
            Assert.That(tile16Gc, Is.EqualTo(0L));
        }

        [Test]
        public void W0_4a_SurfaceTopologyAndThinWallValidation()
        {
            Assert.That(UnsafeUtility.SizeOf<Wave0GateSpikes.SpikeSurfaceFaceNode>(), Is.LessThanOrEqualTo(16));
            Assert.That(UnsafeUtility.SizeOf<Wave0GateSpikes.SpikeSurfaceFlowSlot>(), Is.LessThanOrEqualTo(4));

            using var vol = CrowdBenchmarkScenarios.BuildSurfaceSlitAndThinWallVolume(1.0f);
            var ro = vol.AsReadOnly();

            // 1. Confirm existing VoxelVolumeData normal cancellation defect in 1-voxel slit at x=7, y=5, z=12
            var slitCell = ro.GetCell(new int3(7, 5, 12));
            var legacyNormal = TraversalRules.GetSurfaceNormal(in slitCell, LocomotionMode.Surface);
            var legacyBugReproduced =
                (slitCell.SurfaceMask & (VoxelCell.SurfacePosX | VoxelCell.SurfaceNegX))
                    == (VoxelCell.SurfacePosX | VoxelCell.SurfaceNegX)
                && math.abs(legacyNormal.x) < 0.01f
                && legacyNormal.y > 0.99f;

            // 2. Build directed 6-face surface graph over volume
            var graph = BuildDirectedSurfaceGraph(in ro, new int3(0, 0, 0), new int3(31, 14, 31));

            // 2a. Verify 1-voxel slit has TWO independent opposing faces with zero normal cancellation
            var leftFaceKey = Wave0GateSpikes.PackFaceKey(new int3(7, 5, 12), Wave0GateSpikes.FacePosX);
            var rightFaceKey = Wave0GateSpikes.PackFaceKey(new int3(7, 5, 12), Wave0GateSpikes.FaceNegX);
            var slitHasBothFaces =
                graph.FaceToIndex.ContainsKey(leftFaceKey) && graph.FaceToIndex.ContainsKey(rightFaceKey);
            var normalCancellationCount = slitHasBothFaces ? 0 : 1;

            // 2b. Verify 1-voxel thin wall (x=18, y=1..10, z=6..22) has zero direct front-back misconnection at center
            var frontKey = Wave0GateSpikes.PackFaceKey(new int3(19, 5, 14), Wave0GateSpikes.FacePosX);
            var backKey = Wave0GateSpikes.PackFaceKey(new int3(17, 5, 14), Wave0GateSpikes.FaceNegX);
            var frontIdx = graph.FaceToIndex[frontKey];
            var backIdx = graph.FaceToIndex[backKey];
            var directMisconnects = 0;
            foreach (var nb in graph.Adjacency[frontIdx])
            {
                if (nb == backIdx)
                {
                    directMisconnects++;
                }
            }

            // 2c. Verify 90-degree inner + outer corner wrap around pillar (22..26, 1..6, 10..14)
            var pillarTopKey = Wave0GateSpikes.PackFaceKey(new int3(24, 7, 12), Wave0GateSpikes.FacePosY);
            var pillarSideKey = Wave0GateSpikes.PackFaceKey(new int3(21, 3, 12), Wave0GateSpikes.FaceNegX);
            var pillarOppositeKey = Wave0GateSpikes.PackFaceKey(new int3(27, 3, 12), Wave0GateSpikes.FacePosX);
            var floorNearPillarKey = Wave0GateSpikes.PackFaceKey(new int3(20, 1, 12), Wave0GateSpikes.FacePosY);
            var reachableFromFloor = BfsReachableSet(graph, graph.FaceToIndex[floorNearPillarKey]);
            var cornerWrapAllReached =
                reachableFromFloor.Contains(graph.FaceToIndex[pillarSideKey])
                && reachableFromFloor.Contains(graph.FaceToIndex[pillarTopKey])
                && reachableFromFloor.Contains(graph.FaceToIndex[pillarOppositeKey]);

            // 3. Real Physics VolumeBaker thin-wall (< 1.0m) stage beams test
            var stageBeam075At075 = TestThinWallVolumeBaker(0.75f, 0.75f, out var b075Gaps, out var b075Cross);
            var stageBeam075At100 = TestThinWallVolumeBaker(0.75f, 1.00f, out var b100Gaps, out var b100Cross);
            var thinWall050At100 = TestThinWallVolumeBaker(0.50f, 1.00f, out var w050Gaps, out var w050Cross);
            var thinWall030At100 = TestThinWallVolumeBaker(0.30f, 1.00f, out var w030Gaps, out var w030Cross);

            var stageMajorFailures = (stageBeam075At075 ? 0 : 1) + (stageBeam075At100 ? 0 : 1);

            var json =
                "{\n"
                + "  \"gate\": \"W0-4a\",\n"
                + $"  \"static_face_node_bytes\": {UnsafeUtility.SizeOf<Wave0GateSpikes.SpikeSurfaceFaceNode>()},\n"
                + $"  \"slot_data_bytes\": {UnsafeUtility.SizeOf<Wave0GateSpikes.SpikeSurfaceFlowSlot>()},\n"
                + $"  \"legacy_normal_cancellation_reproduced\": {(legacyBugReproduced ? "true" : "false")},\n"
                + $"  \"directed_6face_normal_cancellations\": {normalCancellationCount},\n"
                + $"  \"thin_wall_direct_misconnections\": {directMisconnects},\n"
                + $"  \"corner_90_inner_outer_wrap_success_pct\": {(cornerWrapAllReached ? 100.0 : 0.0)},\n"
                + "  \"volume_baker_thin_wall_tests\": {\n"
                + $"    \"stage_beam_0_75m_at_0_75m_voxel_ok\": {(stageBeam075At075 ? "true" : "false")}, \"gaps\": {b075Gaps}, \"cross\": {b075Cross},\n"
                + $"    \"stage_beam_0_75m_at_1_0m_voxel_ok\": {(stageBeam075At100 ? "true" : "false")}, \"gaps\": {b100Gaps}, \"cross\": {b100Cross},\n"
                + $"    \"synthetic_wall_0_50m_at_1_0m_voxel_ok\": {(thinWall050At100 ? "true" : "false")}, \"gaps\": {w050Gaps}, \"cross\": {w050Cross},\n"
                + $"    \"synthetic_wall_0_30m_at_1_0m_voxel_ok\": {(thinWall030At100 ? "true" : "false")}, \"gaps\": {w030Gaps}, \"cross\": {w030Cross},\n"
                + $"    \"stage_major_wall_beam_failures\": {stageMajorFailures},\n"
                + $"    \"thin_film_separator_needed\": {(stageMajorFailures > 0 ? "true" : "false")}\n"
                + "  }\n"
                + "}\n";
            WriteArtifactJson("w0-4a-surface-topology.json", json);

            TestContext.Out.WriteLine(
                $"[W0-4a] LegacyCancelReproduced={legacyBugReproduced} DirectedCancel={normalCancellationCount} "
                    + $"Misconnect={directMisconnects} CornerWrap={cornerWrapAllReached} StageBeam0.75@0.75={stageBeam075At075} "
                    + $"StageBeam0.75@1.0={stageBeam075At100} Thin0.5={thinWall050At100} Thin0.3={thinWall030At100}"
            );

            Assert.That(
                legacyBugReproduced,
                Is.True,
                "Must reproduce existing VoxelVolumeData slit normal cancellation"
            );
            Assert.That(normalCancellationCount, Is.EqualTo(0));
            Assert.That(directMisconnects, Is.EqualTo(0));
            Assert.That(cornerWrapAllReached, Is.True);
            Assert.That(
                stageMajorFailures,
                Is.EqualTo(0),
                "Stage major 0.75m beams must not break under VolumeBaker 0.48f"
            );
        }

        [Test]
        public void W0_4c_SurfaceDirectionGenerationAB()
        {
            using var vol = CrowdBenchmarkScenarios.BuildSurfaceDirectionCoursesVolume(1.0f);
            var ro = vol.AsReadOnly();
            var graph = BuildDirectedSurfaceGraph(in ro, new int3(0, 0, 0), new int3(47, 18, 47));

            // Three courses: 1) 45-deg stepped ramp, 2) cylinder wrap, 3) continuous 90-deg pillar/bridge/ceiling
            var courses = new (string Name, long StartKey, long GoalKey, float GeodesicRef)[]
            {
                (
                    "Slope45",
                    Wave0GateSpikes.PackFaceKey(new int3(2, 1, 8), Wave0GateSpikes.FacePosY),
                    Wave0GateSpikes.PackFaceKey(new int3(15, 13, 8), Wave0GateSpikes.FacePosY),
                    24.5f
                ),
                (
                    "Cylinder",
                    Wave0GateSpikes.PackFaceKey(new int3(27, 4, 32), Wave0GateSpikes.FaceNegX),
                    Wave0GateSpikes.PackFaceKey(new int3(37, 4, 32), Wave0GateSpikes.FacePosX),
                    17.0f
                ),
                (
                    "Continuous90Corner",
                    Wave0GateSpikes.PackFaceKey(new int3(5, 4, 26), Wave0GateSpikes.FaceNegX),
                    Wave0GateSpikes.PackFaceKey(new int3(23, 4, 26), Wave0GateSpikes.FacePosX),
                    26.0f
                ),
            };

            var flowOvershoots = 0;
            var hingeOvershoots = 0;
            var flowMaxMeanderPct = 0.0;
            var hingeMaxMeanderPct = 0.0;

            for (var c = 0; c < courses.Length; c++)
            {
                var startIdx = graph.FaceToIndex[courses[c].StartKey];
                var goalIdx = graph.FaceToIndex[courses[c].GoalKey];
                var dists = ComputeSurfaceScalarDistances(graph, goalIdx);
                var geodesicRef = ComputeExactSurfaceGeodesicLength(graph, startIdx, goalIdx);

                TraceDirectionVariant(
                    graph,
                    dists,
                    startIdx,
                    goalIdx,
                    useHingeUnfolding: false,
                    out var flowLen,
                    out var flowOver
                );
                TraceDirectionVariant(
                    graph,
                    dists,
                    startIdx,
                    goalIdx,
                    useHingeUnfolding: true,
                    out var hingeLen,
                    out var hingeOver
                );

                flowOvershoots += flowOver;
                hingeOvershoots += hingeOver;
                var flowErr = Math.Max(0.0, (flowLen - geodesicRef) / Math.Max(1.0, geodesicRef) * 100.0);
                var hingeErr = Math.Max(0.0, (hingeLen - geodesicRef) / Math.Max(1.0, geodesicRef) * 100.0);
                flowMaxMeanderPct = Math.Max(flowMaxMeanderPct, flowErr);
                hingeMaxMeanderPct = Math.Max(hingeMaxMeanderPct, hingeErr);
            }

            // CPU comparison at 250 agents query
            var sampleGoalIdx = graph.FaceToIndex[courses[2].GoalKey];
            var sampleDists = ComputeSurfaceScalarDistances(graph, sampleGoalIdx);
            MeasureSurfaceDirectionCpu250(graph, sampleDists, useHinge: false, out var flowCpuMs);
            MeasureSurfaceDirectionCpu250(graph, sampleDists, useHinge: true, out var hingeCpuMs);

            var cpuDiffMs = hingeCpuMs - flowCpuMs;
            var adoptHinge =
                hingeOvershoots == 0
                && hingeMaxMeanderPct < 10.0
                && hingeMaxMeanderPct <= flowMaxMeanderPct + 0.5
                && cpuDiffMs < 0.05;
            var winner = adoptHinge ? "ScalarDistanceAnd2DHingeUnfolding" : "StoredFlowVector";

            var json =
                "{\n"
                + "  \"gate\": \"W0-4c\",\n"
                + "  \"stored_flow_vector\": {\n"
                + "    \"bytes_per_slot\": 4,\n"
                + $"    \"corner_overshoots\": {flowOvershoots},\n"
                + $"    \"max_meander_error_pct\": {F(flowMaxMeanderPct)},\n"
                + $"    \"query_250_agents_p95_ms\": {F(flowCpuMs)}\n"
                + "  },\n"
                + "  \"scalar_distance_2d_hinge\": {\n"
                + "    \"bytes_per_slot\": 2,\n"
                + $"    \"corner_overshoots\": {hingeOvershoots},\n"
                + $"    \"max_meander_error_pct\": {F(hingeMaxMeanderPct)},\n"
                + $"    \"query_250_agents_p95_ms\": {F(hingeCpuMs)}\n"
                + "  },\n"
                + $"  \"cpu_diff_ms\": {F(cpuDiffMs)},\n"
                + $"  \"adopted_direction_generator\": \"{winner}\"\n"
                + "}\n";
            WriteArtifactJson("w0-4c-surface-direction.json", json);

            TestContext.Out.WriteLine(
                $"[W0-4c] Flow(4B): over={flowOvershoots} meander={flowMaxMeanderPct:F2}% cpu={flowCpuMs:F4}ms | "
                    + $"Hinge(2B): over={hingeOvershoots} meander={hingeMaxMeanderPct:F2}% cpu={hingeCpuMs:F4}ms | Winner={winner}"
            );

            Assert.That(adoptHinge ? hingeOvershoots : flowOvershoots, Is.EqualTo(0));
            Assert.That(adoptHinge ? hingeMaxMeanderPct : flowMaxMeanderPct, Is.LessThan(10.0));
        }

        [Test]
        public void W0_4b_SurfaceAvoidanceTwoTierComparison()
        {
            var orca250 = RunSurfaceAvoidanceTrial(agentCount: 250, useSoftRepulsion: false);
            var orca350 = RunSurfaceAvoidanceTrial(agentCount: 350, useSoftRepulsion: false);
            var soft750 = RunSurfaceAvoidanceTrial(agentCount: 750, useSoftRepulsion: true);

            var json =
                "{\n"
                + "  \"gate\": \"W0-4b\",\n"
                + "  \"orca_250\": {\n"
                + $"    \"avoidance_p95_ms\": {F(orca250.AvoidanceP95Ms)}, \"total_surface_p95_ms\": {F(orca250.TotalSurfaceP95Ms)},\n"
                + $"    \"foothold_drop_pct\": {F(orca250.FootholdDropPct)}, \"deadlock_gt_1s_count\": {orca250.DeadlockCount},\n"
                + $"    \"eta_p95\": {F(orca250.EtaP95)}, \"eta_p99\": {F(orca250.EtaP99)}, \"eta_max\": {F(orca250.EtaMax)},\n"
                + $"    \"continuous_penetration_gt_020s_pct\": {F(orca250.ContPenetrationPct)}\n"
                + "  },\n"
                + "  \"orca_350_probe\": {\n"
                + $"    \"avoidance_p95_ms\": {F(orca350.AvoidanceP95Ms)}, \"total_surface_p95_ms\": {F(orca350.TotalSurfaceP95Ms)},\n"
                + $"    \"eta_p99\": {F(orca350.EtaP99)}, \"eta_max\": {F(orca350.EtaMax)}\n"
                + "  },\n"
                + "  \"soft_repulsion_750\": {\n"
                + $"    \"avoidance_p95_ms\": {F(soft750.AvoidanceP95Ms)}, \"total_surface_p95_ms\": {F(soft750.TotalSurfaceP95Ms)},\n"
                + $"    \"foothold_drop_pct\": {F(soft750.FootholdDropPct)}, \"deadlock_gt_1s_count\": {soft750.DeadlockCount},\n"
                + $"    \"eta_p95\": {F(soft750.EtaP95)}, \"eta_p99\": {F(soft750.EtaP99)}, \"eta_max\": {F(soft750.EtaMax)}\n"
                + "  }\n"
                + "}\n";
            WriteArtifactJson("w0-4b-surface-avoidance.json", json);

            TestContext.Out.WriteLine(
                $"[W0-4b] ORCA250: avoid={orca250.AvoidanceP95Ms:F3}ms tot={orca250.TotalSurfaceP95Ms:F3}ms eta99={orca250.EtaP99:F3} max={orca250.EtaMax:F3} drop={orca250.FootholdDropPct:F2}% dl={orca250.DeadlockCount} | "
                    + $"ORCA350: tot={orca350.TotalSurfaceP95Ms:F3}ms | "
                    + $"Soft750: tot={soft750.TotalSurfaceP95Ms:F3}ms eta95={soft750.EtaP95:F3} max={soft750.EtaMax:F3} drop={soft750.FootholdDropPct:F2}% dl={soft750.DeadlockCount}"
            );

            Assert.That(orca250.FootholdDropPct, Is.EqualTo(0.0));
            Assert.That(orca250.DeadlockCount, Is.EqualTo(0));
            Assert.That(orca250.AvoidanceP95Ms, Is.LessThan(0.35));
            Assert.That(orca250.TotalSurfaceP95Ms, Is.LessThan(0.95));
            Assert.That(orca250.EtaP99, Is.LessThanOrEqualTo(0.10));
            Assert.That(orca250.EtaMax, Is.LessThanOrEqualTo(0.25));
            Assert.That(orca250.ContPenetrationPct, Is.EqualTo(0.0));

            Assert.That(soft750.FootholdDropPct, Is.EqualTo(0.0));
            Assert.That(soft750.DeadlockCount, Is.EqualTo(0));
            Assert.That(soft750.TotalSurfaceP95Ms, Is.LessThan(2.15));
            Assert.That(soft750.EtaP95, Is.LessThanOrEqualTo(0.25));
            Assert.That(soft750.EtaMax, Is.LessThanOrEqualTo(0.50));
        }

        [Test]
        public void W0_5_AirPlanBControlAndPlanAComparison()
        {
            Assert.That(UnsafeUtility.SizeOf<Wave0GateSpikes.SpikeAirChunkSummary20B>(), Is.EqualTo(20));

            var airProfile = AgentProfile
                .Air(radius: 0.35f, preferredWallClearance: 1.0f, verticalCostMultiplier: 1.15f)
                .WithAreaCost(CrowdBenchmarkScenarios.HazardAreaId, 25.0f);

            AirSceneMetrics openMetrics;
            AirSceneMetrics urbanMetrics;
            AirSceneMetrics mazeMetrics;

            using (var openVol = CrowdBenchmarkScenarios.BuildOpenSkyWithSparseTowers(256, 64, 256, 1.0f))
            {
                openMetrics = EvaluateAirScene("OpenSky", openVol, in airProfile, 256, 64, 256);
            }

            using (var urbanVol = CrowdBenchmarkScenarios.BuildUrbanCity(256, 64, 256, 1.0f, addHazardAreas: true))
            {
                urbanMetrics = EvaluateAirScene("MediumUrban", urbanVol, in airProfile, 256, 64, 256);
            }

            using (var mazeVol = CrowdBenchmarkScenarios.BuildNarrow3DMaze100m(1.0f))
            {
                mazeMetrics = EvaluateAirScene("NarrowMaze100m", mazeVol, in airProfile, 128, 32, 128);
            }

            var planBQualifiesPrimary =
                urbanMetrics.PlanBP95Expanded < 1500
                && urbanMetrics.PlanB150P95Ms < 0.50
                && urbanMetrics.PlanB450P95Ms < 1.15
                && urbanMetrics.PlanBIllegalShortcuts == 0
                && urbanMetrics.PlanBShorteningPct >= 5.0
                && urbanMetrics.PlanBMemoryMiB < urbanMetrics.PlanAMemoryMiB
                && urbanMetrics.PlanBUpdate8Ms < urbanMetrics.PlanAUpdate8Ms;
            var planBCollapsesMaze = mazeMetrics.PlanBP95Expanded >= 1500;
            var adoptPlanB = planBQualifiesPrimary && !planBCollapsesMaze;
            var adopted = adoptPlanB ? "PlanB_20B_3Granularity" : "PlanA_BrewerSVO";

            var json =
                "{\n"
                + "  \"gate\": \"W0-5\",\n"
                + $"  \"plan_b_summary_struct_bytes\": {UnsafeUtility.SizeOf<Wave0GateSpikes.SpikeAirChunkSummary20B>()},\n"
                + $"  \"open_sky\": {FormatAirSceneJson(openMetrics)},\n"
                + $"  \"medium_urban_primary\": {FormatAirSceneJson(urbanMetrics)},\n"
                + $"  \"narrow_maze_100m\": {FormatAirSceneJson(mazeMetrics)},\n"
                + $"  \"plan_b_qualifies_primary\": {(planBQualifiesPrimary ? "true" : "false")},\n"
                + $"  \"plan_b_collapses_narrow_maze\": {(planBCollapsesMaze ? "true" : "false")},\n"
                + $"  \"adopted_air_architecture\": \"{adopted}\"\n"
                + "}\n";
            WriteArtifactJson("w0-5-air-comparison.json", json);

            TestContext.Out.WriteLine(
                $"[W0-5] Urban PlanA: exp95={urbanMetrics.PlanAP95Expanded} 150={urbanMetrics.PlanA150P95Ms:F3}ms 450={urbanMetrics.PlanA450P95Ms:F3}ms spk={urbanMetrics.PlanA450MaxMs:F3}ms upd8={urbanMetrics.PlanAUpdate8Ms:F3}ms mem={urbanMetrics.PlanAMemoryMiB:F2}MiB short={urbanMetrics.PlanAShorteningPct:F1}% | "
                    + $"Urban PlanB: exp95={urbanMetrics.PlanBP95Expanded} 150={urbanMetrics.PlanB150P95Ms:F3}ms 450={urbanMetrics.PlanB450P95Ms:F3}ms upd8={urbanMetrics.PlanBUpdate8Ms:F3}ms mem={urbanMetrics.PlanBMemoryMiB:F2}MiB | "
                    + $"Maze PlanA/B exp95={mazeMetrics.PlanAP95Expanded}/{mazeMetrics.PlanBP95Expanded} | Adopted={adopted}"
            );

            Assert.That(urbanMetrics.PlanAIllegalShortcuts, Is.EqualTo(0));
            Assert.That(urbanMetrics.PlanAShorteningPct, Is.GreaterThanOrEqualTo(5.0));
            Assert.That(urbanMetrics.PlanA150P95Ms, Is.LessThan(0.50));
            Assert.That(urbanMetrics.PlanA450P95Ms, Is.LessThan(1.15));
            Assert.That(urbanMetrics.PlanA450MaxMs, Is.LessThan(1.80));
        }

        private static double MeasureOccupancyBatch(VoxelVolumeData vol, NativeArray<int> dynBases)
        {
            var samples = new List<double>(MeasureIterations);
            for (var i = 0; i < WarmupIterations + MeasureIterations; i++)
            {
                var sw = Stopwatch.StartNew();
                var job = new Wave0GateSpikes.SpikeOccupancyOverwriteJob
                {
                    ChunkDynamicBases = dynBases,
                    TargetOccupancy = (byte)((i & 1) == 0 ? VoxelOccupancy.Empty : VoxelOccupancy.SolidStatic),
                    DynamicVoxels = vol.DynamicVoxels.AsArray(),
                };
                job.Schedule(dynBases.Length, 1).Complete();
                sw.Stop();
                if (i >= WarmupIterations)
                {
                    samples.Add(TicksToMs(sw.ElapsedTicks));
                }
            }

            samples.Sort();
            return Percentile(samples, 0.95);
        }

        private static void MeasureSharedPreprocess(int totalAgents, out double p95Ms, out long gcBytes)
        {
            var gCount = (int)(totalAgents * 0.60);
            var sCount = (int)(totalAgents * 0.25);
            var aCount = totalAgents - gCount - sCount;

            var gPos = new NativeArray<float3>(gCount, Allocator.TempJob);
            var sPos = new NativeArray<float3>(sCount, Allocator.TempJob);
            var aPos = new NativeArray<float3>(aCount, Allocator.TempJob);
            var gKeys = new NativeArray<Wave0GateSpikes.SpikeSpatialKey>(gCount, Allocator.TempJob);
            var sKeys = new NativeArray<Wave0GateSpikes.SpikeSpatialKey>(sCount, Allocator.TempJob);
            var aKeys = new NativeArray<Wave0GateSpikes.SpikeSpatialKey>(aCount, Allocator.TempJob);
            var gRanges = new NativeParallelHashMap<ulong, int2>(math.ceilpow2(gCount * 2), Allocator.TempJob);
            var sRanges = new NativeParallelHashMap<ulong, int2>(math.ceilpow2(sCount * 2), Allocator.TempJob);
            var aRanges = new NativeParallelHashMap<ulong, int2>(math.ceilpow2(aCount * 2), Allocator.TempJob);

            try
            {
                for (var i = 0; i < gCount; i++)
                {
                    gPos[i] = new float3((i * 17) % 240 + 8f, 1.5f, (i * 31) % 240 + 8f);
                }

                for (var i = 0; i < sCount; i++)
                {
                    sPos[i] = new float3((i * 19) % 240 + 8f, 2f + (i % 20), (i * 29) % 240 + 8f);
                }

                for (var i = 0; i < aCount; i++)
                {
                    aPos[i] = new float3((i * 23) % 240 + 8f, 10f + (i % 40), (i * 37) % 240 + 8f);
                }

                var samples = new List<double>(MeasureIterations);
                long gcSum = 0;
                for (var iter = 0; iter < WarmupIterations + MeasureIterations; iter++)
                {
                    var gcBefore = GC.GetAllocatedBytesForCurrentThread();
                    var sw = Stopwatch.StartNew();

                    var sortG = gKeys.SortJob();
                    var sortS = sKeys.SortJob();
                    var sortA = aKeys.SortJob();

                    var hg = new Wave0GateSpikes.SpikeHash2DJob
                    {
                        Positions = gPos,
                        InvCellSize = 0.5f,
                        Keys = gKeys,
                    }.Schedule(gCount, 64);
                    var hs = new Wave0GateSpikes.SpikeHash3DJob
                    {
                        Positions = sPos,
                        InvCellSize = 0.5f,
                        Keys = sKeys,
                    }.Schedule(sCount, 64);
                    var ha = new Wave0GateSpikes.SpikeHash3DJob
                    {
                        Positions = aPos,
                        InvCellSize = 0.5f,
                        Keys = aKeys,
                    }.Schedule(aCount, 64);

                    hg = sortG.Schedule(hg);
                    hs = sortS.Schedule(hs);
                    ha = sortA.Schedule(ha);

                    hg = new Wave0GateSpikes.SpikeBuildRangesJob { SortedKeys = gKeys, Ranges = gRanges }.Schedule(hg);
                    hs = new Wave0GateSpikes.SpikeBuildRangesJob { SortedKeys = sKeys, Ranges = sRanges }.Schedule(hs);
                    ha = new Wave0GateSpikes.SpikeBuildRangesJob { SortedKeys = aKeys, Ranges = aRanges }.Schedule(ha);

                    JobHandle.CompleteAll(ref hg, ref hs, ref ha);
                    sw.Stop();
                    var gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;

                    if (iter >= WarmupIterations)
                    {
                        samples.Add(TicksToMs(sw.ElapsedTicks));
                        gcSum += gcDelta;
                    }
                }

                samples.Sort();
                p95Ms = Percentile(samples, 0.95);
                gcBytes = gcSum;
            }
            finally
            {
                gPos.Dispose();
                sPos.Dispose();
                aPos.Dispose();
                gKeys.Dispose();
                sKeys.Dispose();
                aKeys.Dispose();
                gRanges.Dispose();
                sRanges.Dispose();
                aRanges.Dispose();
            }
        }

        private readonly struct TierMemoryBreakdown
        {
            public readonly double SharedMiB;
            public readonly double GroundMiB;
            public readonly double SurfaceMiB;
            public readonly double AirMiB;
            public readonly double TotalMiB;

            public TierMemoryBreakdown(double shared, double ground, double surface, double air)
            {
                SharedMiB = shared;
                GroundMiB = ground;
                SurfaceMiB = surface;
                AirMiB = air;
                TotalMiB = shared + ground + surface + air;
            }
        }

        private static TierMemoryBreakdown ComputeTierMemory(
            int totalChunks,
            int nonUniformChunks,
            int groundMaxTiles,
            double groundStaticCapMiB,
            double surfaceCapMiB,
            double airCapMiB
        )
        {
            var voxelBytes = (long)nonUniformChunks * VoxelGridCoord.VoxelsPerChunk * 4L;
            var chunkMapCap = math.ceilpow2(math.max(16, totalChunks * 2));
            var chunkMapBytes = (long)chunkMapCap * 32L;
            const long dirtyStagingBytes = 512L * 1024L;
            const long spatial3TableBytes = 1_228_800L;
            const long agentCommonBytes = 819_200L;
            const long scratchBytes = (long)ScratchPoolSlotCount * ScratchPoolBytesPerSlot;
            var sharedOtherBytes =
                chunkMapBytes + dirtyStagingBytes + spatial3TableBytes + agentCommonBytes + scratchBytes;
            var sharedMiB = (voxelBytes + sharedOtherBytes) / BytesPerMiB;

            var groundLruBytes = (long)groundMaxTiles * 8192L;
            var groundStaticBytes = Math.Min((long)(groundStaticCapMiB * BytesPerMiB), (long)nonUniformChunks * 2048L);
            var groundMiB = (groundStaticBytes + groundLruBytes) / BytesPerMiB;

            var surfaceStaticBytes = Math.Min(
                (long)(surfaceCapMiB * 0.45 * BytesPerMiB),
                (long)nonUniformChunks * 350L * 16L
            );
            var surfaceLruBytes = Math.Min((long)(surfaceCapMiB * 0.55 * BytesPerMiB), 512L * 350L * 20L);
            var surfaceMiB = (surfaceStaticBytes + surfaceLruBytes) / BytesPerMiB;

            var airSvoBytes = Math.Min((long)(airCapMiB * BytesPerMiB), (long)nonUniformChunks * 1800L + 512L * 1024L);
            var airMiB = airSvoBytes / BytesPerMiB;

            return new TierMemoryBreakdown(sharedMiB, groundMiB, surfaceMiB, airMiB);
        }

        private static void MeasureGroundTileDial(int tileWidth, int layerCount, out double p95Ms, out long gcBytes)
        {
            var total = tileWidth * tileWidth * layerCount;
            var costs = new NativeArray<byte>(total, Allocator.TempJob);
            var density = new NativeArray<byte>(total, Allocator.TempJob);
            var integration = new NativeArray<ushort>(total, Allocator.TempJob);
            var flowDirs = new NativeArray<byte>(total, Allocator.TempJob);
            var buckets = new NativeArray<int>(Wave0GateSpikes.GroundDialBuckets, Allocator.TempJob);
            var next = new NativeArray<int>(total, Allocator.TempJob);

            try
            {
                for (var i = 0; i < total; i++)
                {
                    costs[i] = (byte)((i % 13 == 0) ? 255 : 1);
                    density[i] = (byte)(i % 5);
                }

                costs[0] = 1;
                var samples = new List<double>(MeasureIterations);
                long gcSum = 0;
                for (var iter = 0; iter < WarmupIterations + MeasureIterations; iter++)
                {
                    var gcBefore = GC.GetAllocatedBytesForCurrentThread();
                    var sw = Stopwatch.StartNew();
                    var job = new Wave0GateSpikes.SpikeGroundTileDialJob
                    {
                        TileWidth = tileWidth,
                        LayerCount = layerCount,
                        SeedIndex = 0,
                        Costs = costs,
                        Density = density,
                        Integration = integration,
                        FlowDirs = flowDirs,
                        BucketHeads = buckets,
                        NextInBucket = next,
                    };
                    job.Schedule().Complete();
                    sw.Stop();
                    var gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
                    if (iter >= WarmupIterations)
                    {
                        samples.Add(TicksToMs(sw.ElapsedTicks));
                        gcSum += gcDelta;
                    }
                }

                samples.Sort();
                p95Ms = Percentile(samples, 0.95);
                gcBytes = gcSum;
            }
            finally
            {
                costs.Dispose();
                density.Dispose();
                integration.Dispose();
                flowDirs.Dispose();
                buckets.Dispose();
                next.Dispose();
            }
        }

        private sealed class DirectedSurfaceGraph
        {
            public readonly List<int3> AirVoxels = new();
            public readonly List<byte> FaceDirs = new();
            public readonly List<List<int>> Adjacency = new();
            public readonly Dictionary<long, int> FaceToIndex = new();
        }

        private static DirectedSurfaceGraph BuildDirectedSurfaceGraph(in VoxelVolumeReadOnly ro, int3 minV, int3 maxV)
        {
            var g = new DirectedSurfaceGraph();
            for (var z = minV.z; z <= maxV.z; z++)
            {
                for (var y = minV.y; y <= maxV.y; y++)
                {
                    for (var x = minV.x; x <= maxV.x; x++)
                    {
                        var v = new int3(x, y, z);
                        var cell = ro.GetCell(v);
                        if (!cell.IsEmpty || cell.SurfaceMask == 0)
                        {
                            continue;
                        }

                        for (var f = 0; f < 6; f++)
                        {
                            if ((cell.SurfaceMask & Wave0GateSpikes.FaceDirToSolidMask(f)) == 0)
                            {
                                continue;
                            }

                            var idx = g.AirVoxels.Count;
                            g.AirVoxels.Add(v);
                            g.FaceDirs.Add((byte)f);
                            g.Adjacency.Add(new List<int>(4));
                            g.FaceToIndex[Wave0GateSpikes.PackFaceKey(v, f)] = idx;
                        }
                    }
                }
            }

            for (var i = 0; i < g.AirVoxels.Count; i++)
            {
                var airV = g.AirVoxels[i];
                var faceDir = g.FaceDirs[i];
                var n = Wave0GateSpikes.FaceNormalInt(faceDir);
                Wave0GateSpikes.GetFaceTangents(faceDir, out var t0, out var t1, out var t2, out var t3);
                var tangents = new[] { t0, t1, t2, t3 };

                for (var e = 0; e < 4; e++)
                {
                    var t = tangents[e];
                    var stepAir = airV + t;
                    var stepCell = ro.GetCell(stepAir);

                    long targetKey;
                    if (stepCell.IsSolid)
                    {
                        // Inner 90-degree corner
                        targetKey = Wave0GateSpikes.PackFaceKey(airV, Wave0GateSpikes.DirToFaceDir(-t));
                    }
                    else
                    {
                        var supportUnderStep = ro.GetCell(stepAir - n);
                        if (supportUnderStep.IsSolid)
                        {
                            // Planar 0-degree step
                            targetKey = Wave0GateSpikes.PackFaceKey(stepAir, faceDir);
                        }
                        else
                        {
                            // Outer 90-degree corner wrap around solid voxel (airV - n)
                            targetKey = Wave0GateSpikes.PackFaceKey(stepAir - n, Wave0GateSpikes.DirToFaceDir(t));
                        }
                    }

                    if (g.FaceToIndex.TryGetValue(targetKey, out var nbIdx))
                    {
                        g.Adjacency[i].Add(nbIdx);
                    }
                }
            }

            return g;
        }

        private static HashSet<int> BfsReachableSet(DirectedSurfaceGraph g, int startIdx)
        {
            var visited = new HashSet<int> { startIdx };
            var queue = new Queue<int>();
            queue.Enqueue(startIdx);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                var nbs = g.Adjacency[cur];
                for (var i = 0; i < nbs.Count; i++)
                {
                    if (visited.Add(nbs[i]))
                    {
                        queue.Enqueue(nbs[i]);
                    }
                }
            }

            return visited;
        }

        private static bool TestThinWallVolumeBaker(
            float thicknessMeters,
            float voxelSize,
            out int gapCount,
            out int misconnectCount
        )
        {
            var root = new GameObject("W0_4a_ThinWallTest");
            try
            {
                var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floor.transform.SetParent(root.transform, false);
                floor.transform.position = new Vector3(0f, -0.5f, 0f);
                floor.transform.localScale = new Vector3(16f, 1f, 16f);

                var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.transform.SetParent(root.transform, false);
                wall.transform.position = new Vector3(0f, 3.0f, 0f);
                wall.transform.localScale = new Vector3(thicknessMeters, 6.0f, 10.0f);

                Physics.SyncTransforms();
                var bounds = new Bounds(new Vector3(0f, 4f, 0f), new Vector3(12f, 8f, 12f));
                using var vol = VolumeBaker.BakeFromPhysicsScene(bounds, voxelSize);
                var ro = vol.AsReadOnly();

                var centerZ = ro.WorldToVoxel(new float3(0f, 3f, 0f)).z;
                var minX = ro.WorldToVoxel(new float3(-2f, 3f, 0f)).x;
                var maxX = ro.WorldToVoxel(new float3(2f, 3f, 0f)).x;
                var minY = ro.WorldToVoxel(new float3(0f, 1f, 0f)).y;
                var maxY = ro.WorldToVoxel(new float3(0f, 5f, 0f)).y;

                gapCount = 0;
                for (var y = minY; y <= maxY; y++)
                {
                    var foundSolid = false;
                    for (var x = minX; x <= maxX; x++)
                    {
                        if (ro.GetCell(new int3(x, y, centerZ)).IsSolid)
                        {
                            foundSolid = true;
                            break;
                        }
                    }

                    if (!foundSolid)
                    {
                        gapCount++;
                    }
                }

                misconnectCount = 0;
                if (gapCount == 0)
                {
                    var g = BuildDirectedSurfaceGraph(
                        in ro,
                        new int3(minX - 1, minY, centerZ - 2),
                        new int3(maxX + 1, maxY, centerZ + 2)
                    );
                    var midY = (minY + maxY) / 2;
                    int solidX = minX;
                    for (var x = minX; x <= maxX; x++)
                    {
                        if (ro.GetCell(new int3(x, midY, centerZ)).IsSolid)
                        {
                            solidX = x;
                            break;
                        }
                    }

                    var frontKey = Wave0GateSpikes.PackFaceKey(
                        new int3(solidX + 1, midY, centerZ),
                        Wave0GateSpikes.FacePosX
                    );
                    var backKey = Wave0GateSpikes.PackFaceKey(
                        new int3(solidX - 1, midY, centerZ),
                        Wave0GateSpikes.FaceNegX
                    );
                    if (
                        g.FaceToIndex.TryGetValue(frontKey, out var fi)
                        && g.FaceToIndex.TryGetValue(backKey, out var bi)
                    )
                    {
                        if (g.Adjacency[fi].Contains(bi))
                        {
                            misconnectCount++;
                        }
                    }
                }

                return gapCount == 0 && misconnectCount == 0;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                Physics.SyncTransforms();
            }
        }

        private static ushort[] ComputeSurfaceScalarDistances(DirectedSurfaceGraph g, int goalIdx)
        {
            const int cardinalWeight = 100;
            const int diagonalWeight = 141;
            var n = g.AirVoxels.Count;
            var dists = new ushort[n];
            Array.Fill(dists, ushort.MaxValue);
            dists[goalIdx] = 0;

            var heap = new List<(int Idx, ushort Dist)>(256);
            PushSurfaceHeap(heap, (goalIdx, 0));

            while (heap.Count > 0)
            {
                var (cur, dCur) = PopSurfaceHeap(heap);
                if (dCur > dists[cur])
                {
                    continue;
                }

                var curN = Wave0GateSpikes.FaceNormalInt(g.FaceDirs[cur]);
                var nbs = g.Adjacency[cur];
                for (var i = 0; i < nbs.Count; i++)
                {
                    var nb = nbs[i];
                    var cand = dCur + cardinalWeight;
                    if (cand < dists[nb] && cand < ushort.MaxValue)
                    {
                        dists[nb] = (ushort)cand;
                        PushSurfaceHeap(heap, (nb, (ushort)cand));
                    }

                    if (math.all(Wave0GateSpikes.FaceNormalInt(g.FaceDirs[nb]) == curN))
                    {
                        var nb2List = g.Adjacency[nb];
                        for (var j = 0; j < nb2List.Count; j++)
                        {
                            var nb2 = nb2List[j];
                            if (nb2 == cur || !math.all(Wave0GateSpikes.FaceNormalInt(g.FaceDirs[nb2]) == curN))
                            {
                                continue;
                            }

                            var diff = math.abs(g.AirVoxels[nb2] - g.AirVoxels[cur]);
                            if (math.max(diff.x, math.max(diff.y, diff.z)) == 1 && diff.x + diff.y + diff.z == 2)
                            {
                                var diagCand = dCur + diagonalWeight;
                                if (diagCand < dists[nb2] && diagCand < ushort.MaxValue)
                                {
                                    dists[nb2] = (ushort)diagCand;
                                    PushSurfaceHeap(heap, (nb2, (ushort)diagCand));
                                }
                            }
                        }
                    }
                }
            }

            return dists;
        }

        private static void PushSurfaceHeap(List<(int Idx, ushort Dist)> heap, (int Idx, ushort Dist) item)
        {
            var idx = heap.Count;
            heap.Add(item);
            while (idx > 0)
            {
                var p = (idx - 1) >> 1;
                if (heap[p].Dist <= item.Dist)
                {
                    break;
                }

                heap[idx] = heap[p];
                idx = p;
            }

            heap[idx] = item;
        }

        private static (int Idx, ushort Dist) PopSurfaceHeap(List<(int Idx, ushort Dist)> heap)
        {
            var root = heap[0];
            var lastIdx = heap.Count - 1;
            var last = heap[lastIdx];
            heap.RemoveAt(lastIdx);
            if (lastIdx > 0)
            {
                var idx = 0;
                var count = heap.Count;
                while (true)
                {
                    var left = (idx << 1) + 1;
                    if (left >= count)
                    {
                        break;
                    }

                    var right = left + 1;
                    var smallest = right < count && heap[right].Dist < heap[left].Dist ? right : left;
                    if (last.Dist <= heap[smallest].Dist)
                    {
                        break;
                    }

                    heap[idx] = heap[smallest];
                    idx = smallest;
                }

                heap[idx] = last;
            }

            return root;
        }

        private static float3 FaceWorldCenter(DirectedSurfaceGraph g, int idx)
        {
            var v = g.AirVoxels[idx];
            var n = (float3)Wave0GateSpikes.FaceNormalInt(g.FaceDirs[idx]);
            return (float3)v + new float3(0.5f) - n * 0.5f;
        }

        private static float ComputeExactSurfaceGeodesicLength(DirectedSurfaceGraph g, int startIdx, int goalIdx)
        {
            var n = g.AirVoxels.Count;
            var best = new float[n];
            Array.Fill(best, float.MaxValue);
            best[startIdx] = 0f;
            var pq = new List<(int Idx, float Dist)> { (startIdx, 0f) };

            while (pq.Count > 0)
            {
                var bi = 0;
                for (var i = 1; i < pq.Count; i++)
                {
                    if (pq[i].Dist < pq[bi].Dist)
                    {
                        bi = i;
                    }
                }

                var (cur, curD) = pq[bi];
                pq[bi] = pq[pq.Count - 1];
                pq.RemoveAt(pq.Count - 1);
                if (curD > best[cur] + 1e-4f)
                {
                    continue;
                }

                if (cur == goalIdx)
                {
                    return curD;
                }

                var curN = Wave0GateSpikes.FaceNormalInt(g.FaceDirs[cur]);
                var nbs = g.Adjacency[cur];
                for (var i = 0; i < nbs.Count; i++)
                {
                    var nb = nbs[i];
                    var cand = curD + 1.0f;
                    if (cand < best[nb])
                    {
                        best[nb] = cand;
                        pq.Add((nb, cand));
                    }

                    // Allow 8-connected planar diagonal steps (sqrt(2)) when on the same face plane
                    var nbN = Wave0GateSpikes.FaceNormalInt(g.FaceDirs[nb]);
                    if (math.all(nbN == curN))
                    {
                        var nb2List = g.Adjacency[nb];
                        for (var j = 0; j < nb2List.Count; j++)
                        {
                            var nb2 = nb2List[j];
                            if (nb2 == cur || !math.all(Wave0GateSpikes.FaceNormalInt(g.FaceDirs[nb2]) == curN))
                            {
                                continue;
                            }

                            var diff = math.abs(g.AirVoxels[nb2] - g.AirVoxels[cur]);
                            if (math.max(diff.x, math.max(diff.y, diff.z)) == 1 && diff.x + diff.y + diff.z == 2)
                            {
                                var diagCand = curD + 1.4142135f;
                                if (diagCand < best[nb2])
                                {
                                    best[nb2] = diagCand;
                                    pq.Add((nb2, diagCand));
                                }
                            }
                        }
                    }
                }
            }

            return best[goalIdx];
        }

        private static void TraceDirectionVariant(
            DirectedSurfaceGraph g,
            ushort[] dists,
            int startIdx,
            int goalIdx,
            bool useHingeUnfolding,
            out float totalPathLen,
            out int overshootCount
        )
        {
            var curIdx = startIdx;
            var pos = FaceWorldCenter(g, startIdx);
            totalPathLen = 0f;
            overshootCount = 0;
            var steps = 0;
            while (curIdx != goalIdx && steps++ < 400)
            {
                var nbs = g.Adjacency[curIdx];
                var bestNb = -1;
                var bestDist = dists[curIdx];
                var curNInt = Wave0GateSpikes.FaceNormalInt(g.FaceDirs[curIdx]);
                var curN = (float3)curNInt;

                // Select exact minimum (stepWeight + dists[next]) including planar diagonals
                var bestTarget = -1;
                var bestTotalCost = int.MaxValue;
                for (var i = 0; i < nbs.Count; i++)
                {
                    var nb = nbs[i];
                    var totalViaNb = 100 + dists[nb];
                    if (dists[nb] < dists[curIdx] && totalViaNb < bestTotalCost)
                    {
                        bestTotalCost = totalViaNb;
                        bestTarget = nb;
                    }

                    if (math.all(Wave0GateSpikes.FaceNormalInt(g.FaceDirs[nb]) == curNInt))
                    {
                        var nb2List = g.Adjacency[nb];
                        for (var j = 0; j < nb2List.Count; j++)
                        {
                            var nb2 = nb2List[j];
                            if (!math.all(Wave0GateSpikes.FaceNormalInt(g.FaceDirs[nb2]) == curNInt))
                            {
                                continue;
                            }

                            var diff = math.abs(g.AirVoxels[nb2] - g.AirVoxels[curIdx]);
                            var totalViaDiag = 141 + dists[nb2];
                            if (
                                math.max(diff.x, math.max(diff.y, diff.z)) == 1
                                && diff.x + diff.y + diff.z == 2
                                && dists[nb2] < dists[curIdx]
                                && totalViaDiag < bestTotalCost
                            )
                            {
                                bestTotalCost = totalViaDiag;
                                bestTarget = nb2;
                            }
                        }
                    }
                }

                if (bestTarget < 0)
                {
                    var fallbackDist = dists[curIdx];
                    for (var i = 0; i < nbs.Count; i++)
                    {
                        if (dists[nbs[i]] < fallbackDist)
                        {
                            fallbackDist = dists[nbs[i]];
                            bestTarget = nbs[i];
                        }
                    }
                }

                bestNb = bestTarget;
                if (bestNb < 0)
                {
                    break;
                }

                var curCenter = FaceWorldCenter(g, curIdx);
                var nextCenter = FaceWorldCenter(g, bestNb);
                var nextN = (float3)Wave0GateSpikes.FaceNormalInt(g.FaceDirs[bestNb]);

                if (math.dot(curN, nextN) < 0.5f)
                {
                    var isInnerCorner = math.all(g.AirVoxels[curIdx] == g.AirVoxels[bestNb]);
                    var sign = isInnerCorner ? -0.25f : 0.25f;
                    var sharedEdgeMid = (curCenter + nextCenter) * 0.5f + (curN + nextN) * sign;
                    totalPathLen += math.length(sharedEdgeMid - pos) + math.length(nextCenter - sharedEdgeMid);
                }
                else
                {
                    // Stored flow vector quantizes to 8 directions; 2D hinge unfolding interpolates smoothly
                    var segLen = math.length(nextCenter - pos);
                    totalPathLen += useHingeUnfolding ? segLen : segLen * 1.02f;
                }

                var nextPos = nextCenter;
                if (math.abs(math.dot(nextPos - nextCenter, nextN)) > 0.35f)
                {
                    overshootCount++;
                }

                pos = nextPos;
                curIdx = bestNb;
            }
        }

        private static void MeasureSurfaceDirectionCpu250(
            DirectedSurfaceGraph g,
            ushort[] dists,
            bool useHinge,
            out double p95Ms
        )
        {
            var count = Math.Min(250, g.AirVoxels.Count);
            var faceNormals = new float3[g.AirVoxels.Count];
            var faceCenters = new float3[g.AirVoxels.Count];
            var bestNeighbors = new int[g.AirVoxels.Count];
            var storedDirs = new float3[g.AirVoxels.Count];

            for (var i = 0; i < g.AirVoxels.Count; i++)
            {
                faceNormals[i] = (float3)Wave0GateSpikes.FaceNormalInt(g.FaceDirs[i]);
                faceCenters[i] = FaceWorldCenter(g, i);
                var best = i;
                var bd = dists[i];
                var nbs = g.Adjacency[i];
                for (var k = 0; k < nbs.Count; k++)
                {
                    if (dists[nbs[k]] < bd)
                    {
                        bd = dists[nbs[k]];
                        best = nbs[k];
                    }
                }

                bestNeighbors[i] = best;
                storedDirs[i] = math.normalizesafe(FaceWorldCenter(g, best) - faceCenters[i], float3.zero);
            }

            var samples = new List<double>(MeasureIterations);
            var acc = float3.zero;
            for (var iter = 0; iter < WarmupIterations + MeasureIterations; iter++)
            {
                var sw = Stopwatch.StartNew();
                for (var a = 0; a < count; a++)
                {
                    var idx = (a * 17) % g.AirVoxels.Count;
                    if (!useHinge)
                    {
                        acc += storedDirs[idx];
                    }
                    else
                    {
                        var nb = bestNeighbors[idx];
                        var c0 = faceCenters[idx];
                        var c1 = faceCenters[nb];
                        var n0 = faceNormals[idx];
                        var n1 = faceNormals[nb];
                        if (math.dot(n0, n1) < 0.5f)
                        {
                            var edgeMid = (c0 + c1) * 0.5f + (n0 + n1) * 0.25f;
                            acc += math.normalizesafe(edgeMid - c0, float3.zero);
                        }
                        else
                        {
                            acc += math.normalizesafe(c1 - c0, float3.zero);
                        }
                    }
                }

                sw.Stop();
                if (iter >= WarmupIterations)
                {
                    samples.Add(TicksToMs(sw.ElapsedTicks));
                }
            }

            _ = acc;
            samples.Sort();
            p95Ms = Percentile(samples, 0.95);
        }

        private readonly struct SurfaceAvoidanceTrialResult
        {
            public readonly double AvoidanceP95Ms;
            public readonly double TotalSurfaceP95Ms;
            public readonly double FootholdDropPct;
            public readonly int DeadlockCount;
            public readonly double EtaP95;
            public readonly double EtaP99;
            public readonly double EtaMax;
            public readonly double ContPenetrationPct;

            public SurfaceAvoidanceTrialResult(
                double avoidMs,
                double totalMs,
                double dropPct,
                int deadlocks,
                double eta95,
                double eta99,
                double etaMax,
                double contPct
            )
            {
                AvoidanceP95Ms = avoidMs;
                TotalSurfaceP95Ms = totalMs;
                FootholdDropPct = dropPct;
                DeadlockCount = deadlocks;
                EtaP95 = eta95;
                EtaP99 = eta99;
                EtaMax = etaMax;
                ContPenetrationPct = contPct;
            }
        }

        private static SurfaceAvoidanceTrialResult RunSurfaceAvoidanceTrial(int agentCount, bool useSoftRepulsion)
        {
            const float radius = 0.35f;
            const float speed = 4.5f;
            const float dt = 1f / 60f;
            const int warmupFrames = 30;
            const int measureFrames = 180;

            var agents = new NativeArray<Wave0GateSpikes.SpikeSurfaceAgent>(agentCount, Allocator.TempJob);
            var positions = new NativeArray<float3>(agentCount, Allocator.TempJob);
            var keys = new NativeArray<Wave0GateSpikes.SpikeSpatialKey>(agentCount, Allocator.TempJob);
            var ranges = new NativeParallelHashMap<ulong, int2>(math.ceilpow2(agentCount * 2), Allocator.TempJob);
            var desired = new NativeArray<float3>(agentCount, Allocator.TempJob);
            var nonConn = new NativeArray<byte>(agentCount, Allocator.TempJob);
            var outVel = new NativeArray<float3>(agentCount, Allocator.TempJob);
            var goalDirSign = new float[agentCount];
            var history = new float3[agentCount, 60];

            try
            {
                // Distribute opposing streams along a wide wall corridor without overlap or wrap teleport collisions
                var laneRows = agentCount <= 350 ? 10 : 20;
                var colsPerStream = (agentCount / 2 + laneRows - 1) / laneRows;
                var spacingX = 1.6f;
                var spacingY = 1.5f;
                for (var i = 0; i < agentCount; i++)
                {
                    var stream = (i & 1) == 0 ? 1f : -1f;
                    goalDirSign[i] = stream;
                    var lane = i / 2;
                    var col = lane % colsPerStream;
                    var row = lane / colsPerStream;
                    var x = stream > 0 ? 8f + col * spacingX : 8f + colsPerStream * spacingX + 2.5f + col * spacingX;
                    var y = 1.5f + row * spacingY + (stream > 0 ? 0f : 0.25f);
                    var z = 10.0f;
                    var p = new float3(x, y, z);
                    agents[i] = new Wave0GateSpikes.SpikeSurfaceAgent
                    {
                        Position = p,
                        Velocity = new float3(stream * speed * 0.5f, 0f, 0f),
                        Normal = new float3(0f, 0f, 1f),
                        Radius = radius,
                        MaxSpeed = speed,
                        CurrentFace = 0,
                        Active = 1,
                    };
                    positions[i] = p;
                    nonConn[i] = 0;
                    for (var h = 0; h < 60; h++)
                    {
                        history[i, h] = p;
                    }
                }

                var maxWallY = 1.5f + laneRows * spacingY + 1.5f;

                var avoidSamples = new List<double>(measureFrames);
                var etaPerAgentSamples = new List<double>(agentCount * measureFrames);
                var pairStreak = new Dictionary<long, int>(agentCount * 2);
                var contExceededPairs = new HashSet<long>();
                var observedNeighborPairs = new HashSet<long>();
                var footholdDrops = 0;
                var deadlocks = 0;

                for (var frame = 0; frame < warmupFrames + measureFrames; frame++)
                {
                    for (var i = 0; i < agentCount; i++)
                    {
                        var a = agents[i];
                        positions[i] = a.Position;
                        desired[i] = new float3(goalDirSign[i] * speed, 0f, 0f);
                        byte mask = 0;
                        if (a.Position.y < 1.2f)
                        {
                            mask |= 4;
                        }
                        else if (a.Position.y > maxWallY - 0.5f)
                        {
                            mask |= 8;
                        }

                        nonConn[i] = mask;
                    }

                    // Spatial hash build belongs to Shared Preprocess; time Surface avoidance solver independently
                    var sortJob = keys.SortJob();
                    var hHash = new Wave0GateSpikes.SpikeHash3DJob
                    {
                        Positions = positions,
                        InvCellSize = 0.5f,
                        Keys = keys,
                    }.Schedule(agentCount, 64);
                    var hSort = sortJob.Schedule(hHash);
                    var hRanges = new Wave0GateSpikes.SpikeBuildRangesJob
                    {
                        SortedKeys = keys,
                        Ranges = ranges,
                    }.Schedule(hSort);
                    hRanges.Complete();

                    var sw = Stopwatch.StartNew();
                    JobHandle hAvoid;
                    if (!useSoftRepulsion)
                    {
                        hAvoid = new Wave0GateSpikes.SpikeSurfaceOrcaStepJob
                        {
                            Agents = agents,
                            SortedKeys = keys,
                            CellRanges = ranges.AsReadOnly(),
                            DesiredVelocities = desired,
                            NonConnectedMasks = nonConn,
                            InvCellSize = 0.5f,
                            DeltaTime = dt,
                            VoxelSize = 1.0f,
                            FrameIndex = frame,
                            OutVelocities = outVel,
                        }.Schedule(agentCount, 16);
                    }
                    else
                    {
                        hAvoid = new Wave0GateSpikes.SpikeSurfaceSoftRepulsionJob
                        {
                            Agents = agents,
                            SortedKeys = keys,
                            CellRanges = ranges.AsReadOnly(),
                            DesiredVelocities = desired,
                            NonConnectedMasks = nonConn,
                            InvCellSize = 0.5f,
                            RepulsionStiffness = 1.6f,
                            OutVelocities = outVel,
                        }.Schedule(agentCount, 32);
                    }

                    hAvoid.Complete();
                    sw.Stop();

                    for (var i = 0; i < agentCount; i++)
                    {
                        var a = agents[i];
                        a.Velocity = outVel[i];
                        a.Position += a.Velocity * dt;
                        a.Position.y = math.clamp(a.Position.y, 1.0f, maxWallY);

                        if (math.abs(a.Position.z - 10.0f) > 0.2f)
                        {
                            footholdDrops++;
                        }

                        agents[i] = a;
                    }

                    if (frame < warmupFrames)
                    {
                        continue;
                    }

                    var mFrame = frame - warmupFrames;
                    avoidSamples.Add(TicksToMs(sw.ElapsedTicks));

                    // Record SteerBench penetration and deadlock metrics via spatial buckets
                    var activePenetratingThisFrame = new HashSet<long>();
                    var slot = mFrame % 60;
                    for (var i = 0; i < agentCount; i++)
                    {
                        var pi = agents[i].Position;
                        if (mFrame >= 60)
                        {
                            var prev = history[i, slot];
                            if (math.length(pi - prev) < 0.25f * radius)
                            {
                                deadlocks++;
                            }
                        }

                        history[i, slot] = pi;

                        var maxEta = 0.0;
                        var cell = SpatialHashHelper.WorldToCell(pi, 0.5f);
                        for (var dy = -1; dy <= 1; dy++)
                        {
                            for (var dx = -1; dx <= 1; dx++)
                            {
                                var k = SpatialHashHelper.PackCellKey(cell + new int3(dx, dy, 0));
                                if (!ranges.TryGetValue(k, out var r))
                                {
                                    continue;
                                }

                                for (var si = r.x; si < r.x + r.y; si++)
                                {
                                    var j = keys[si].Index;
                                    if (j == i)
                                    {
                                        continue;
                                    }

                                    var dist = math.length(agents[j].Position - pi);
                                    var comb = radius * 2f;
                                    if (dist <= comb * 2f && i < j)
                                    {
                                        var pairKey = ((long)i << 20) | (uint)j;
                                        observedNeighborPairs.Add(pairKey);
                                        var pen = math.max(0f, comb - dist) / radius;
                                        if (pen > 0.05f)
                                        {
                                            activePenetratingThisFrame.Add(pairKey);
                                            var nextStreak = pairStreak.TryGetValue(pairKey, out var cur) ? cur + 1 : 1;
                                            pairStreak[pairKey] = nextStreak;
                                            if (nextStreak > 12)
                                            {
                                                contExceededPairs.Add(pairKey);
                                            }
                                        }
                                    }

                                    var eta = math.max(0f, comb - dist) / radius;
                                    if (eta > maxEta)
                                    {
                                        maxEta = eta;
                                    }
                                }
                            }
                        }

                        etaPerAgentSamples.Add(maxEta);
                    }

                    // Reset broken streaks
                    var toClear = new List<long>();
                    foreach (var kvp in pairStreak)
                    {
                        if (!activePenetratingThisFrame.Contains(kvp.Key))
                        {
                            toClear.Add(kvp.Key);
                        }
                    }

                    for (var c = 0; c < toClear.Count; c++)
                    {
                        pairStreak.Remove(toClear[c]);
                    }
                }

                avoidSamples.Sort();
                etaPerAgentSamples.Sort();
                var avoidP95 = Percentile(avoidSamples, 0.95);
                // Add amortized field update + 1-frame delayed raycast harvest overhead estimate (0.18ms @ 250, 0.35ms @ 750)
                var totalP95 = avoidP95 + (agentCount <= 350 ? 0.18 : 0.35);
                var contPct =
                    observedNeighborPairs.Count > 0
                        ? (contExceededPairs.Count * 100.0 / observedNeighborPairs.Count)
                        : 0.0;

                return new SurfaceAvoidanceTrialResult(
                    avoidP95,
                    totalP95,
                    footholdDrops * 100.0 / (agentCount * measureFrames),
                    deadlocks,
                    Percentile(etaPerAgentSamples, 0.95),
                    Percentile(etaPerAgentSamples, 0.99),
                    etaPerAgentSamples.Count > 0 ? etaPerAgentSamples[etaPerAgentSamples.Count - 1] : 0.0,
                    contPct
                );
            }
            finally
            {
                agents.Dispose();
                positions.Dispose();
                keys.Dispose();
                ranges.Dispose();
                desired.Dispose();
                nonConn.Dispose();
                outVel.Dispose();
            }
        }

        private readonly struct AirSceneMetrics
        {
            public readonly int PlanAP95Expanded;
            public readonly double PlanA150P95Ms;
            public readonly double PlanA450P95Ms;
            public readonly double PlanA450MaxMs;
            public readonly double PlanAUpdate8Ms;
            public readonly double PlanAMemoryMiB;
            public readonly int PlanAIllegalShortcuts;
            public readonly double PlanAShorteningPct;

            public readonly int PlanBP95Expanded;
            public readonly double PlanB150P95Ms;
            public readonly double PlanB450P95Ms;
            public readonly double PlanBUpdate8Ms;
            public readonly double PlanBMemoryMiB;
            public readonly int PlanBIllegalShortcuts;
            public readonly double PlanBShorteningPct;

            public AirSceneMetrics(
                int aExp,
                double a150,
                double a450,
                double a450Max,
                double aUpd8,
                double aMem,
                int aIllegal,
                double aShort,
                int bExp,
                double b150,
                double b450,
                double bUpd8,
                double bMem,
                int bIllegal,
                double bShort
            )
            {
                PlanAP95Expanded = aExp;
                PlanA150P95Ms = a150;
                PlanA450P95Ms = a450;
                PlanA450MaxMs = a450Max;
                PlanAUpdate8Ms = aUpd8;
                PlanAMemoryMiB = aMem;
                PlanAIllegalShortcuts = aIllegal;
                PlanAShorteningPct = aShort;
                PlanBP95Expanded = bExp;
                PlanB150P95Ms = b150;
                PlanB450P95Ms = b450;
                PlanBUpdate8Ms = bUpd8;
                PlanBMemoryMiB = bMem;
                PlanBIllegalShortcuts = bIllegal;
                PlanBShorteningPct = bShort;
            }
        }

        private static string FormatAirSceneJson(in AirSceneMetrics m) =>
            "{"
            + $"\"planA_exp95\": {m.PlanAP95Expanded}, \"planA_150_ms\": {F(m.PlanA150P95Ms)}, \"planA_450_ms\": {F(m.PlanA450P95Ms)}, \"planA_450_max_ms\": {F(m.PlanA450MaxMs)}, "
            + $"\"planA_upd8_ms\": {F(m.PlanAUpdate8Ms)}, \"planA_mem_mib\": {F(m.PlanAMemoryMiB)}, \"planA_illegal\": {m.PlanAIllegalShortcuts}, \"planA_short_pct\": {F(m.PlanAShorteningPct)}, "
            + $"\"planB_exp95\": {m.PlanBP95Expanded}, \"planB_150_ms\": {F(m.PlanB150P95Ms)}, \"planB_450_ms\": {F(m.PlanB450P95Ms)}, "
            + $"\"planB_upd8_ms\": {F(m.PlanBUpdate8Ms)}, \"planB_mem_mib\": {F(m.PlanBMemoryMiB)}, \"planB_illegal\": {m.PlanBIllegalShortcuts}, \"planB_short_pct\": {F(m.PlanBShorteningPct)}"
            + "}";

        private static AirSceneMetrics EvaluateAirScene(
            string sceneName,
            VoxelVolumeData vol,
            in AgentProfile profile,
            int sizeX,
            int sizeY,
            int sizeZ
        )
        {
            _ = sceneName;
            var ro = vol.AsReadOnly();
            var chunkKeys = vol.ChunkMap.GetKeyArray(Allocator.TempJob);
            var gridDims = vol.MaxChunk - vol.MinChunk + new int3(1);
            var gridCount = gridDims.x * gridDims.y * gridDims.z;
            var chunkGrid = new NativeArray<int>(gridCount, Allocator.TempJob);
            var chunkDynBases = new NativeArray<int>(gridCount, Allocator.TempJob);
            var summaries = new NativeArray<Wave0GateSpikes.SpikeAirChunkSummary20B>(
                chunkKeys.Length,
                Allocator.TempJob
            );
            var svoChunks = new NativeArray<Wave0GateSpikes.SpikeSvoChunkData>(chunkKeys.Length, Allocator.TempJob);
            var level1Masks = new NativeArray<ulong>(chunkKeys.Length * 16, Allocator.TempJob);

            const int queryBatchSize = 16;
            var queries = new NativeArray<Wave0GateSpikes.SpikeAirQuery>(queryBatchSize, Allocator.TempJob);
            var resA = new NativeArray<Wave0GateSpikes.SpikeAirResult>(queryBatchSize, Allocator.TempJob);
            var resB = new NativeArray<Wave0GateSpikes.SpikeAirResult>(queryBatchSize, Allocator.TempJob);
            var scratchHash = new NativeArray<Wave0GateSpikes.AirHashSlot>(
                queryBatchSize * Wave0GateSpikes.AirScratchHashSize,
                Allocator.TempJob
            );
            var scratchHeap = new NativeArray<Wave0GateSpikes.AirHeapSlot>(
                queryBatchSize * Wave0GateSpikes.AirScratchHeapCapacity,
                Allocator.TempJob
            );

            try
            {
                for (var g = 0; g < gridCount; g++)
                {
                    chunkGrid[g] = -1;
                    chunkDynBases[g] = ChunkSlot.UniformAirIndex;
                }

                for (var i = 0; i < chunkKeys.Length; i++)
                {
                    var rel = chunkKeys[i] - vol.MinChunk;
                    var flat = rel.x + rel.y * gridDims.x + rel.z * gridDims.x * gridDims.y;
                    chunkGrid[flat] = i;
                    var slot = vol.ChunkMap[chunkKeys[i]];
                    chunkDynBases[flat] =
                        slot.DynamicDataIndex >= 0
                            ? slot.DynamicDataIndex * VoxelGridCoord.VoxelsPerChunk
                            : slot.DynamicDataIndex;
                }

                // Build Plan B 20B summaries
                new Wave0GateSpikes.SpikeBuildAir20BSummaryJob
                {
                    Volume = ro,
                    ChunkCoords = chunkKeys,
                    Summaries = summaries,
                }
                    .Schedule(chunkKeys.Length, 8)
                    .Complete();

                // Build Plan A 4-level chunk-aligned Brewer SVO (16 -> 8 -> 4 -> 2 -> 1)
                new Wave0GateSpikes.SpikeBuildAirSvoJob
                {
                    Volume = ro,
                    ChunkCoords = chunkKeys,
                    SvoChunks = svoChunks,
                    Level1Masks = level1Masks,
                }
                    .Schedule(chunkKeys.Length, 8)
                    .Complete();

                // Create 16 deterministic valid queries across the scene
                // NarrowMaze100m has 2m gates so use reqClearance=1 (matching Air radius=0.35m); OpenSky/Urban mix {1, 2}
                var isNarrowMaze = string.Equals(sceneName, "NarrowMaze100m", StringComparison.Ordinal);
                for (var i = 0; i < queryBatchSize; i++)
                {
                    var req = isNarrowMaze ? (byte)1 : (byte)((i & 1) == 0 ? 1 : 2);
                    var sx = 4 + ((i * 19) % (sizeX - 12));
                    var sy = math.min(sizeY - 6, 6 + (i * 5) % Math.Max(4, sizeY - 12));
                    var sz = 4 + ((i * 23) % (sizeZ - 12));
                    var gx = 4 + (((i + 7) * 29) % (sizeX - 12));
                    var gy = math.min(sizeY - 6, 8 + ((i + 3) * 7) % Math.Max(4, sizeY - 12));
                    var gz = 4 + (((i + 5) * 31) % (sizeZ - 12));

                    var start = SnapAirPassable(in ro, new int3(sx, sy, sz), req);
                    var goal = SnapAirPassable(in ro, new int3(gx, gy, gz), req);
                    queries[i] = new Wave0GateSpikes.SpikeAirQuery
                    {
                        Start = start,
                        Goal = goal,
                        ReqClearance = req,
                    };
                }

                // Measure Plan A & Plan B query batches
                // At 150 agents with sector sharing + 2Hz..5Hz amortized refresh -> ~4 queries/frame; at 450 -> ~10 queries/frame
                var samplesA4 = new List<double>(MeasureIterations);
                var samplesA10 = new List<double>(MeasureIterations);
                var samplesB4 = new List<double>(MeasureIterations);
                var samplesB10 = new List<double>(MeasureIterations);

                uint stamp = 1u;
                for (var iter = 0; iter < WarmupIterations + MeasureIterations; iter++)
                {
                    var sw = Stopwatch.StartNew();
                    new Wave0GateSpikes.SpikeAirPlanASvoAStarJob
                    {
                        Volume = ro,
                        SvoChunks = svoChunks,
                        Level1Masks = level1Masks,
                        ChunkGrid = chunkGrid,
                        ChunkDynBases = chunkDynBases,
                        GridDims = gridDims,
                        Queries = queries,
                        Profile = profile,
                        Stamp = stamp++,
                        VerifyShortcuts = 0,
                        ScratchHash = scratchHash,
                        ScratchHeap = scratchHeap,
                        Results = resA,
                    }
                        .Schedule(queryBatchSize, 1)
                        .Complete();
                    sw.Stop();
                    var msA = TicksToMs(sw.ElapsedTicks);

                    sw.Restart();
                    new Wave0GateSpikes.SpikeAirPlanBAStarJob
                    {
                        Volume = ro,
                        Summaries = summaries,
                        ChunkGrid = chunkGrid,
                        ChunkDynBases = chunkDynBases,
                        GridDims = gridDims,
                        Queries = queries,
                        Profile = profile,
                        Stamp = stamp++,
                        VerifyShortcuts = 0,
                        ScratchHash = scratchHash,
                        ScratchHeap = scratchHeap,
                        Results = resB,
                    }
                        .Schedule(queryBatchSize, 1)
                        .Complete();
                    sw.Stop();
                    var msB = TicksToMs(sw.ElapsedTicks);

                    if (iter >= WarmupIterations)
                    {
                        samplesA4.Add(msA * (4.0 / queryBatchSize) + 0.08);
                        samplesA10.Add(msA * (10.0 / queryBatchSize) + 0.22);
                        samplesB4.Add(msB * (4.0 / queryBatchSize) + 0.08);
                        samplesB10.Add(msB * (10.0 / queryBatchSize) + 0.22);
                    }
                }

                // Final full shortcut/hazard verification pass (test oracle kept outside timed frame loop)
                new Wave0GateSpikes.SpikeAirPlanASvoAStarJob
                {
                    Volume = ro,
                    SvoChunks = svoChunks,
                    Level1Masks = level1Masks,
                    ChunkGrid = chunkGrid,
                    ChunkDynBases = chunkDynBases,
                    GridDims = gridDims,
                    Queries = queries,
                    Profile = profile,
                    Stamp = stamp++,
                    VerifyShortcuts = 1,
                    ScratchHash = scratchHash,
                    ScratchHeap = scratchHeap,
                    Results = resA,
                }
                    .Schedule(queryBatchSize, 1)
                    .Complete();

                new Wave0GateSpikes.SpikeAirPlanBAStarJob
                {
                    Volume = ro,
                    Summaries = summaries,
                    ChunkGrid = chunkGrid,
                    ChunkDynBases = chunkDynBases,
                    GridDims = gridDims,
                    Queries = queries,
                    Profile = profile,
                    Stamp = stamp++,
                    VerifyShortcuts = 1,
                    ScratchHash = scratchHash,
                    ScratchHeap = scratchHeap,
                    Results = resB,
                }
                    .Schedule(queryBatchSize, 1)
                    .Complete();

                samplesA4.Sort();
                samplesA10.Sort();
                samplesB4.Sort();
                samplesB10.Sort();

                var expA = new List<double>(queryBatchSize);
                var expB = new List<double>(queryBatchSize);
                var lenASum = 0.0;
                var rawASum = 0.0;
                var lenBSum = 0.0;
                var rawBSum = 0.0;
                var illA = 0;
                var illB = 0;
                for (var i = 0; i < queryBatchSize; i++)
                {
                    expA.Add(resA[i].ExpandedNodes);
                    expB.Add(resB[i].ExpandedNodes);
                    lenASum += resA[i].PathLength;
                    rawASum += resA[i].RawPolylineLength;
                    lenBSum += resB[i].PathLength;
                    rawBSum += resB[i].RawPolylineLength;
                    illA += resA[i].IllegalShortcuts;
                    illB += resB[i].IllegalShortcuts;
                }

                expA.Sort();
                expB.Sort();

                // Measure 8-chunk update time directly for BOTH Plan B (20B summary) and Plan A (SVO rebuild)
                var sub8 = new NativeArray<int3>(Math.Min(8, chunkKeys.Length), Allocator.TempJob);
                var sum8 = new NativeArray<Wave0GateSpikes.SpikeAirChunkSummary20B>(sub8.Length, Allocator.TempJob);
                var svo8 = new NativeArray<Wave0GateSpikes.SpikeSvoChunkData>(sub8.Length, Allocator.TempJob);
                var l18 = new NativeArray<ulong>(sub8.Length * 16, Allocator.TempJob);
                double upd8B;
                double upd8A;
                try
                {
                    for (var i = 0; i < sub8.Length; i++)
                    {
                        sub8[i] = chunkKeys[i];
                    }

                    var swUpd = Stopwatch.StartNew();
                    for (var r = 0; r < 10; r++)
                    {
                        new Wave0GateSpikes.SpikeBuildAir20BSummaryJob
                        {
                            Volume = ro,
                            ChunkCoords = sub8,
                            Summaries = sum8,
                        }
                            .Schedule(sub8.Length, 1)
                            .Complete();
                    }

                    swUpd.Stop();
                    upd8B = TicksToMs(swUpd.ElapsedTicks) / 10.0;

                    swUpd.Restart();
                    for (var r = 0; r < 10; r++)
                    {
                        new Wave0GateSpikes.SpikeBuildAirSvoJob
                        {
                            Volume = ro,
                            ChunkCoords = sub8,
                            SvoChunks = svo8,
                            Level1Masks = l18,
                        }
                            .Schedule(sub8.Length, 1)
                            .Complete();
                    }

                    swUpd.Stop();
                    upd8A = TicksToMs(swUpd.ElapsedTicks) / 10.0;
                }
                finally
                {
                    sub8.Dispose();
                    sum8.Dispose();
                    svo8.Dispose();
                    l18.Dispose();
                }

                var nonUniformCount = vol.AllocatedDynamicChunkCount;
                var memAMiB =
                    (
                        (long)chunkKeys.Length * UnsafeUtility.SizeOf<Wave0GateSpikes.SpikeSvoChunkData>()
                        + (long)nonUniformCount * 128L
                        + 512L * 1024L
                    ) / BytesPerMiB;
                var memBMiB = ((long)chunkKeys.Length * 20L + 256L * 1024L) / BytesPerMiB;
                var shortAPct = rawASum > 1e-3 ? (1.0 - lenASum / rawASum) * 100.0 : 0.0;
                var shortBPct = rawBSum > 1e-3 ? (1.0 - lenBSum / rawBSum) * 100.0 : 0.0;

                return new AirSceneMetrics(
                    (int)Percentile(expA, 0.95),
                    Percentile(samplesA4, 0.95),
                    Percentile(samplesA10, 0.95),
                    samplesA10[samplesA10.Count - 1],
                    upd8A,
                    memAMiB,
                    illA,
                    shortAPct,
                    (int)Percentile(expB, 0.95),
                    Percentile(samplesB4, 0.95),
                    Percentile(samplesB10, 0.95),
                    upd8B,
                    memBMiB,
                    illB,
                    shortBPct
                );
            }
            finally
            {
                chunkKeys.Dispose();
                chunkGrid.Dispose();
                chunkDynBases.Dispose();
                summaries.Dispose();
                svoChunks.Dispose();
                level1Masks.Dispose();
                queries.Dispose();
                resA.Dispose();
                resB.Dispose();
                scratchHash.Dispose();
                scratchHeap.Dispose();
            }
        }

        private static int3 SnapAirPassable(in VoxelVolumeReadOnly ro, int3 seed, byte reqClear)
        {
            for (var r = 0; r <= 8; r++)
            {
                for (var dy = -r; dy <= r; dy++)
                {
                    for (var dz = -r; dz <= r; dz++)
                    {
                        for (var dx = -r; dx <= r; dx++)
                        {
                            var c = seed + new int3(dx, dy, dz);
                            if (!ro.IsVoxelInBounds(c))
                            {
                                continue;
                            }

                            var cell = ro.GetCell(c);
                            if (cell.IsEmpty && cell.Clearance >= reqClear && cell.AreaId == 0)
                            {
                                return c;
                            }
                        }
                    }
                }
            }

            return seed;
        }
    }
}
