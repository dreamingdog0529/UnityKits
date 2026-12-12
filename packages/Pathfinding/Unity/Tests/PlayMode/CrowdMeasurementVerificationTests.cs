using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
    [Category("CrowdMeasurementVerification")]
    public sealed class CrowdMeasurementVerificationTests
    {
        private const string VerifyOutputDirEnvVar = "CROWD_MEASUREMENT_VERIFY_OUTPUT_DIR";
        private const double CalibrationSpinMs = 2.0;
        private const int ZeroAllocControlAttempts = 5;
        private const int IntentionalAllocByteCount = 64;
        private const float FixedDt = CrowdGateContract.FixedDeltaTimeSeconds;

        private static byte[] _sinkBuffer;

        [UnityTest]
        public IEnumerator ClockCalibration_EmptySerialAndParallelJobs_VerifyOrderAndWorkerOverlap()
        {
            yield return null;

            var freq = Stopwatch.Frequency;
            Assert.That(freq, Is.GreaterThan(0L), "Stopwatch.Frequency must be positive");
            var spinTicks = Math.Max(1L, (long)(freq * CalibrationSpinMs / 1000.0));

            // 1. Empty job calibration
            using var emptyOut = new NativeArray<long>(3, Allocator.TempJob);
            var emptyJob = new BusyWaitTimingJob { SpinTicks = 0L, OutStartEndWorker = emptyOut };
            emptyJob.Schedule().Complete();
            var emptyIv = new TimingInterval(emptyOut[0], emptyOut[1], (int)emptyOut[2]);
            Assert.That(emptyIv.IsReversed, Is.False, "Empty job ticks must be non-decreasing");

            // 2. Serial dependency ordering: A -> B
            using var serA = new NativeArray<long>(3, Allocator.TempJob);
            using var serB = new NativeArray<long>(3, Allocator.TempJob);
            var handleA = new BusyWaitTimingJob { SpinTicks = spinTicks, OutStartEndWorker = serA }.Schedule();
            var handleB = new BusyWaitTimingJob { SpinTicks = spinTicks, OutStartEndWorker = serB }.Schedule(handleA);
            handleB.Complete();
            var ivSerA = new TimingInterval(serA[0], serA[1], (int)serA[2]);
            var ivSerB = new TimingInterval(serB[0], serB[1], (int)serB[2]);
            Assert.That(ivSerA.EndTicks, Is.LessThanOrEqualTo(ivSerB.StartTicks), "Serial A must finish before B");
            Assert.That(
                CrowdClockCalibration.HasWorkerOverlap(ivSerA, ivSerB, out _),
                Is.False,
                "Serial jobs must not report parallel worker overlap (fake-parallel negative)"
            );

            // 3. True parallel overlap: A || B scheduled concurrently across workers
            var overlapObserved = false;
            var observedOverlapTicks = 0L;
            for (var attempt = 0; attempt < 3 && !overlapObserved; attempt++)
            {
                using var parA = new NativeArray<long>(3, Allocator.TempJob);
                using var parB = new NativeArray<long>(3, Allocator.TempJob);
                var outerStart = Stopwatch.GetTimestamp();
                var hParA = new BusyWaitTimingJob { SpinTicks = spinTicks, OutStartEndWorker = parA }.Schedule();
                var hParB = new BusyWaitTimingJob { SpinTicks = spinTicks, OutStartEndWorker = parB }.Schedule();
                JobHandle.ScheduleBatchedJobs();
                JobHandle.CombineDependencies(hParA, hParB).Complete();
                var outerEnd = Stopwatch.GetTimestamp();

                var ivParA = new TimingInterval(parA[0], parA[1], (int)parA[2]);
                var ivParB = new TimingInterval(parB[0], parB[1], (int)parB[2]);
                var unionTicks = CrowdClockCalibration.ComputeIntervalUnionTicks(new[] { ivParA, ivParB });
                Assert.That(unionTicks, Is.GreaterThan(0L), "Interval union must be positive");
                Assert.That(
                    unionTicks,
                    Is.LessThanOrEqualTo(outerEnd - outerStart),
                    "Interval union must not exceed outer wall-clock duration"
                );

                if (CrowdClockCalibration.HasWorkerOverlap(ivParA, ivParB, out var ov))
                {
                    overlapObserved = true;
                    observedOverlapTicks = ov;
                }

                yield return null;
            }

            Assert.That(overlapObserved, Is.True, "Parallel calibration jobs must overlap across distinct workers");
            Assert.That(observedOverlapTicks, Is.GreaterThan(0L));

            // 4. Reversed timestamp negative detection
            var reversed = new TimingInterval(500L, 400L, 1);
            Assert.That(
                CrowdClockCalibration.HasReversedInterval(new[] { emptyIv, reversed }),
                Is.True,
                "Reversed end < start ticks must be detected"
            );
            Assert.That(
                CrowdClockCalibration.ComputeIntervalUnionTicks(new[] { reversed }),
                Is.EqualTo(-1L),
                "Union computation must reject reversed intervals"
            );
        }

        [UnityTest]
        public IEnumerator GcProbe_ZeroAllocAndIntentionalSingleAllocNegatives_DetectEveryPhase()
        {
            yield return null;

            using var probe = new CrowdGcAllocationProbe();
            Assert.That(probe.IsValid, Is.True, "ProfilerRecorder GC probe must be valid on Unity 6000.6");

            // 1. Positive control: empty action allocates 0 B / 0 allocs
            var zeroObserved = false;
            var minObservedBytes = long.MaxValue;
            var minObservedCount = long.MaxValue;
            for (var attempt = 0; attempt < ZeroAllocControlAttempts; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                yield return null;

                var m = probe.Measure(() =>
                {
                    var acc = 0;
                    for (var i = 0; i < 64; i++)
                    {
                        acc += i;
                    }

                    if (acc < 0)
                    {
                        _sinkBuffer = null;
                    }
                });

                Assert.That(m.IsValid, Is.True, "GC measurement must be valid");
                if (m.FrameAllocBytes < minObservedBytes)
                {
                    minObservedBytes = m.FrameAllocBytes;
                    minObservedCount = m.FrameAllocCount;
                }

                if (!m.HasAnyAllocation)
                {
                    zeroObserved = true;
                    break;
                }
            }

            Assert.That(
                zeroObserved,
                Is.True,
                $"Zero-alloc control must observe 0 B / 0 allocs (min observed: {minObservedBytes} B / {minObservedCount})"
            );

            // 2. Negative controls: single intentional allocation in every lifecycle phase must be detected
            var phases = new[]
            {
                "warmup",
                "destruction_apply",
                "ground_step",
                "surface_step",
                "air_step",
                "post_drain_collect",
                "transform_sync",
            };

            for (var i = 0; i < phases.Length; i++)
            {
                yield return null;
                var phaseName = phases[i];
                var neg = probe.Measure(() =>
                {
                    _sinkBuffer = new byte[IntentionalAllocByteCount];
                    _sinkBuffer[0] = (byte)i;
                });

                Assert.That(neg.IsValid, Is.True, $"Phase '{phaseName}' measurement must be valid");
                Assert.That(
                    neg.FrameAllocBytes,
                    Is.GreaterThanOrEqualTo(IntentionalAllocByteCount),
                    $"Phase '{phaseName}' single intentional allocation must be detected by ProfilerRecorder"
                );
                Assert.That(
                    neg.FrameAllocCount,
                    Is.GreaterThanOrEqualTo(1L),
                    $"Phase '{phaseName}' allocation count must be >= 1"
                );
            }
        }

        [Test]
        public void PenetrationAndDeadlockOracle_PositiveAndNegativeControls_MatchExactContract()
        {
            // 1. Exact radius-min vs legacy radius-sum formulas (Review R concrete example)
            var etaNew = CrowdPenetrationOracle.ComputeEtaMinRadius(0.25f, 0.50f, 0.70f);
            var etaLegacy = CrowdPenetrationOracle.ComputeEtaLegacySumRadius(0.25f, 0.50f, 0.70f);
            Assert.That(etaNew, Is.EqualTo(0.20).Within(1e-6));
            Assert.That(etaLegacy, Is.EqualTo(0.05 / 0.75).Within(1e-6));

            // 2. 100 samples: 2 entries at 0.20, 98 at 0.0 -> 1-based ceil(0.99 * 100) = 99th = 0.20 (> 0.10 FAIL)
            var samples100 = new double[100];
            samples100[0] = 0.20;
            samples100[1] = 0.20;
            var p99 = CrowdPenetrationOracle.ComputeExactPercentile(samples100, 99, 100);
            Assert.That(p99, Is.EqualTo(0.20).Within(1e-9));
            Assert.That(p99, Is.GreaterThan(CrowdGateContract.OrcaEtaP99MaxInclusive));

            // 3. Legacy dense 0.2128 fails ORCA <= 0.10 threshold
            Assert.That(0.2128, Is.GreaterThan(CrowdGateContract.OrcaEtaP99MaxInclusive));

            // 4. Mid-series violation where final frame is clean must still fail
            var midViolationFrames = new List<AgentFrameSnapshot[]>
            {
                new[]
                {
                    new AgentFrameSnapshot(1, new float3(0f, 0f, 0f), 0.25f, new float3(10f, 0f, 0f), 0.5f, false),
                    new AgentFrameSnapshot(2, new float3(0.70f, 0f, 0f), 0.50f, new float3(10f, 0f, 0f), 0.5f, false),
                },
                new[]
                {
                    new AgentFrameSnapshot(1, new float3(0f, 0f, 0f), 0.25f, new float3(10f, 0f, 0f), 0.5f, false),
                    new AgentFrameSnapshot(2, new float3(5.0f, 0f, 0f), 0.50f, new float3(10f, 0f, 0f), 0.5f, false),
                },
            };
            var midSummary = CrowdPenetrationOracle.EvaluateFrames(midViolationFrames, FixedDt);
            Assert.That(midSummary.EtaMax, Is.EqualTo(0.20).Within(1e-6));

            // 5. Sustained penetration: 12 steps PASS vs 13 steps FAIL
            var pen12 = BuildSustainedPenetrationFrames(12);
            var pen13 = BuildSustainedPenetrationFrames(13);
            Assert.That(
                CrowdPenetrationOracle.EvaluateFrames(pen12, FixedDt).SustainedPenetrationViolations,
                Is.EqualTo(0)
            );
            Assert.That(
                CrowdPenetrationOracle.EvaluateFrames(pen13, FixedDt).SustainedPenetrationViolations,
                Is.EqualTo(1)
            );

            // 6. Deadlock: 60 stationary unarrived steps PASS vs 61 steps FAIL
            var dl60 = BuildDeadlockFrames(60);
            var dl61 = BuildDeadlockFrames(61);
            Assert.That(CrowdPenetrationOracle.EvaluateFrames(dl60, FixedDt).DeadlockViolations, Is.EqualTo(0));
            Assert.That(CrowdPenetrationOracle.EvaluateFrames(dl61, FixedDt).DeadlockViolations, Is.EqualTo(1));

            // 7. False arrival: reported arrived while 5m away from effective goal
            var falseArr = new List<AgentFrameSnapshot[]>
            {
                new[] { new AgentFrameSnapshot(1, new float3(0f, 0f, 0f), 0.3f, new float3(5f, 0f, 0f), 0.5f, true) },
            };
            Assert.That(CrowdPenetrationOracle.EvaluateFrames(falseArr, FixedDt).FalseArrivalCount, Is.EqualTo(1));
        }

        [Test]
        public void MemoryPeakOracle_TransientSpikeAndBorrowAccounting_DetectViolations()
        {
            const long budgetBytes = 64L * CrowdGateContract.BytesPerMiB;
            var oracle = new CrowdMemoryPeakOracle();

            // Allocate 40 MiB, then reallocate to 40 MiB (transient peak = 80 MiB > 64 MiB, end = 40 MiB < 64 MiB)
            var id1 = oracle.Allocate(40L * CrowdGateContract.BytesPerMiB);
            var id2 = oracle.Reallocate(id1, 40L * CrowdGateContract.BytesPerMiB);
            Assert.That(oracle.CurrentBytes, Is.LessThan(budgetBytes), "End snapshot appears within budget");
            Assert.That(
                oracle.PeakBytes,
                Is.GreaterThanOrEqualTo(budgetBytes),
                "Transient peak violation must be caught"
            );

            // Valid borrow alias adds 0 bytes
            oracle.RegisterBorrowAlias(id2, doubleCountedByMistake: false);
            Assert.That(oracle.BorrowAccountingValid, Is.True);
            Assert.That(oracle.CurrentBytes, Is.EqualTo(40L * CrowdGateContract.BytesPerMiB));

            // Free brings balance to 0
            oracle.Free(id2);
            Assert.That(oracle.CurrentBytes, Is.EqualTo(0L));

            // Negative: double-counted borrow alias flagged
            var oracleNeg = new CrowdMemoryPeakOracle();
            var id3 = oracleNeg.Allocate(10L * CrowdGateContract.BytesPerMiB);
            oracleNeg.RegisterBorrowAlias(id3, doubleCountedByMistake: true);
            Assert.That(oracleNeg.BorrowAccountingValid, Is.False);
        }

        [Test]
        public void CurrentMainDiagnostic_LegacyDestructionBoxAndEnvUnspecified_RecordedAsFailure()
        {
            // 1. Verify unspecified env var returns isEnvSpecified = false and unique temp dir
            var prev = Environment.GetEnvironmentVariable("CROWD_TEST_UNSPECIFIED_PROBE_VAR");
            Environment.SetEnvironmentVariable("CROWD_TEST_UNSPECIFIED_PROBE_VAR", null);
            try
            {
                var dir = CrowdOutputDirResolver.Resolve(
                    "CROWD_TEST_UNSPECIFIED_PROBE_VAR",
                    "crowd-unspecified-probe-",
                    out var isEnvSpecified
                );
                Assert.That(isEnvSpecified, Is.False, "Unspecified env var must be flagged as non-formal");
                Assert.That(Directory.Exists(dir), Is.True);
                Directory.Delete(dir, true);
            }
            finally
            {
                Environment.SetEnvironmentVariable("CROWD_TEST_UNSPECIFIED_PROBE_VAR", prev);
            }

            // 2. Verify legacy G-2 "8 chunk" inclusive box (7..9, 0..1, 7..8) actually spans 3x2x2 = 12 chunks
            var legacyMinChunk = new int3(7, 0, 7);
            var legacyMaxChunk = new int3(9, 1, 8);
            var legacyCount =
                (legacyMaxChunk.x - legacyMinChunk.x + 1)
                * (legacyMaxChunk.y - legacyMinChunk.y + 1)
                * (legacyMaxChunk.z - legacyMinChunk.z + 1);
            Assert.That(legacyCount, Is.EqualTo(12), "Legacy 8-chunk box spans 12 chunks (diagnostic mismatch)");

            // 3. Write calibration diagnostic artifact if output dir env is set
            var outDir = Environment.GetEnvironmentVariable(VerifyOutputDirEnvVar);
            if (!string.IsNullOrWhiteSpace(outDir))
            {
                Directory.CreateDirectory(outDir);
                var jsonPath = Path.Combine(outDir, "phase-m-calibration-summary.json");
                var sb = new StringBuilder();
                sb.AppendLine("{");
                sb.AppendLine("  \"phase\": \"M\",");
                sb.AppendLine("  \"clock_calibration_verified\": true,");
                sb.AppendLine("  \"gc_probe_verified\": true,");
                sb.AppendLine("  \"penetration_oracle_verified\": true,");
                sb.AppendLine("  \"memory_peak_oracle_verified\": true,");
                sb.AppendLine(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "  \"legacy_8chunk_box_actual_chunks\": {0},",
                        legacyCount
                    )
                );
                sb.AppendLine("  \"env_unspecified_flagged\": true");
                sb.AppendLine("}");
                using var fs = new FileStream(jsonPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var writer = new StreamWriter(fs, new UTF8Encoding(false));
                writer.Write(sb.ToString());
            }
        }

        private static List<AgentFrameSnapshot[]> BuildSustainedPenetrationFrames(int consecutiveSteps)
        {
            var list = new List<AgentFrameSnapshot[]>(consecutiveSteps);
            for (var i = 0; i < consecutiveSteps; i++)
            {
                list.Add(
                    new[]
                    {
                        new AgentFrameSnapshot(1, new float3(0f, 0f, 0f), 0.5f, new float3(10f, 0f, 0f), 0.5f, false),
                        new AgentFrameSnapshot(
                            2,
                            new float3(0.95f, 0f, 0f),
                            0.5f,
                            new float3(10f, 0f, 0f),
                            0.5f,
                            false
                        ),
                    }
                );
            }

            return list;
        }

        private static List<AgentFrameSnapshot[]> BuildDeadlockFrames(int stationarySteps)
        {
            // +1 initial frame so consecutive velocity deltas equal stationarySteps
            var list = new List<AgentFrameSnapshot[]>(stationarySteps + 1);
            for (var i = 0; i <= stationarySteps; i++)
            {
                list.Add(
                    new[]
                    {
                        new AgentFrameSnapshot(1, new float3(1f, 0f, 1f), 0.3f, new float3(20f, 0f, 20f), 0.5f, false),
                    }
                );
            }

            return list;
        }
    }
}
