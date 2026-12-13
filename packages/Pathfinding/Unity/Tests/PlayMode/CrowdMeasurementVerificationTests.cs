using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using UnityKits.Pathfinding.Crowd.Internal;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
    [Category("CrowdStage1Calibration")]
    public sealed class CrowdMeasurementVerificationTests
    {
        private const float FixedDt = 1f / 60f;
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

        [UnityTest]
        public IEnumerator Stage1_Calibration_SmallWorld_PathBC_Clock_Native()
        {
            var cfg = CrowdGateConfigLoader.LoadFromRepoOrDefaults();
            var outDir = Environment.GetEnvironmentVariable("CROWD_STAGE1_OUT_DIR");
            var tempMode = string.IsNullOrWhiteSpace(outDir);
            var workDir = tempMode
                ? Path.Combine(Path.GetTempPath(), "unitykits-stage1-cal-" + Guid.NewGuid().ToString("N"))
                : outDir;
            Directory.CreateDirectory(workDir);

            var rawProfilePath = Path.Combine(workDir, "cal_playmode_pathb.raw");
            if (File.Exists(rawProfilePath))
            {
                File.Delete(rawProfilePath);
            }

            using var rig = CrowdPlayModeWorldRig.CreateSmallCalibrationWorld(cfg.SmallWorldSeed);
            using var sink = new CrowdMeasurementSink(8192);
            rig.World.AttachMeasurementSink(sink);

            // Warmup 3 steps + 1 worker probe job init so Burst/JobStruct reflection finishes before profiling
            sink.ArmInjection(CrowdTraceSite.GroundStep, 16, targetStepId: 0L);
            for (var w = 0; w < 3; w++)
            {
                rig.UpdateMovingGoals(w, cfg.SmallGoalCount);
                rig.World.Step(FixedDt);
                rig.SyncAllTransforms(FixedDt);
            }

            rig.World.CompletePendingPhysicsQueries();
            sink.Reset();

            var zeroFrames = new int[cfg.ZeroAllocLoops];
            var zeroSpanIds = new long[cfg.ZeroAllocLoops];
            var zeroThreadBytes = new long[cfg.ZeroAllocLoops];

            var singleSizes = new[] { 4096, 64 };
            var singleFrames = new int[singleSizes.Length];
            var singleSpanIds = new long[singleSizes.Length];
            var singleThreadBytes = new long[singleSizes.Length];

            var injectionSites = new[]
            {
                CrowdTraceSite.Warmup,
                CrowdTraceSite.GroundStep,
                CrowdTraceSite.SurfaceStep,
                CrowdTraceSite.AirStep,
                CrowdTraceSite.PostDrainCollect,
                CrowdTraceSite.TransformSync,
                CrowdTraceSite.DestructionApply,
            };
            var injectionSlots = new int[injectionSites.Length];
            var injectionFrames = new int[injectionSites.Length];

            int bgFrame;
            long bgSpanId;
            int delayedBeforeFrame;
            int finalDrainFrame;

            var recordedUnityFrames = new List<int>(128);
            var prevEnabled = Profiler.enabled;
            var prevBin = Profiler.enableBinaryLog;
            var prevLog = Profiler.logFile;

            long[] pathCBytes;
            long[] pathCCount;
            bool pathCWrapped;

            using (var pathC = new PathCFrameCapture(512))
            {
                Assert.That(pathC.Valid, Is.True, "Path-C ProfilerRecorder must be valid");
                try
                {
                    Profiler.logFile = rawProfilePath;
                    Profiler.enableBinaryLog = true;
                    Profiler.enabled = true;
                    yield return null;
                    recordedUnityFrames.Add(Time.frameCount);

                    // 1. Zero-alloc control loops (5 frames)
                    for (var i = 0; i < cfg.ZeroAllocLoops; i++)
                    {
                        var spanId = sink.NextSpanId();
                        zeroSpanIds[i] = spanId;
                        zeroFrames[i] = Time.frameCount;
                        var b0 = GC.GetAllocatedBytesForCurrentThread();
                        CrowdMeasurementMarkers.BeginWithSpanId(
                            CrowdMeasurementMarkers.CalibrationSentinelMarker,
                            spanId
                        );
                        var acc = 0;
                        for (var k = 0; k < 64; k++)
                        {
                            acc += k;
                        }

                        CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.CalibrationSentinelMarker);
                        zeroThreadBytes[i] = GC.GetAllocatedBytesForCurrentThread() - b0;
                        if (acc < 0)
                        {
                            UnityEngine.Debug.Log(acc);
                        }

                        yield return null;
                        recordedUnityFrames.Add(Time.frameCount);
                    }

                    // 2. Single-alloc probes (4096 B, 64 B)
                    for (var i = 0; i < singleSizes.Length; i++)
                    {
                        var req = singleSizes[i];
                        var spanId = sink.NextSpanId();
                        singleSpanIds[i] = spanId;
                        singleFrames[i] = Time.frameCount;
                        var b0 = GC.GetAllocatedBytesForCurrentThread();
                        CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.SingleAllocProbeMarker, spanId);
                        var buf = new byte[req];
                        buf[0] = 7;
                        GC.KeepAlive(buf);
                        CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.SingleAllocProbeMarker);
                        singleThreadBytes[i] = GC.GetAllocatedBytesForCurrentThread() - b0;
                        yield return null;
                        recordedUnityFrames.Add(Time.frameCount);
                    }

                    // 3. GC controls: background_only, delayed_job_before_harvest, final_drain_only
                    bgSpanId = sink.NextSpanId();
                    bgFrame = Time.frameCount;
                    CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.BackgroundProbeMarker, bgSpanId);
                    var bgBuf = new byte[128];
                    bgBuf[0] = 3;
                    GC.KeepAlive(bgBuf);
                    CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.BackgroundProbeMarker);
                    yield return null;
                    recordedUnityFrames.Add(Time.frameCount);

                    delayedBeforeFrame = Time.frameCount;
                    rig.World.Step(FixedDt);
                    yield return null;
                    recordedUnityFrames.Add(Time.frameCount);

                    finalDrainFrame = Time.frameCount;
                    rig.World.CompletePendingPhysicsQueries();
                    yield return null;
                    recordedUnityFrames.Add(Time.frameCount);

                    // 4. 7-site controlled 64 B injection (one site per frame; DestructionApply last to avoid StepDestruction in subsequent frames)
                    var stepCounter = 10;
                    for (var i = 0; i < injectionSites.Length; i++)
                    {
                        var site = injectionSites[i];
                        var slot = sink.ArmInjection(site, cfg.InjectionPayloadBytes, targetStepId: 0L);
                        injectionSlots[i] = slot;
                        injectionFrames[i] = Time.frameCount;

                        switch (site)
                        {
                            case CrowdTraceSite.Warmup:
                                rig.UpdateMovingGoals(stepCounter++, cfg.SmallGoalCount);
                                break;
                            case CrowdTraceSite.DestructionApply:
                                rig.World.ApplyBoxDestructionImmediate(
                                    new Vector3(20f, 1f, 20f),
                                    new Vector3(24f, 4f, 24f),
                                    solid: false
                                );
                                break;
                            case CrowdTraceSite.GroundStep:
                            case CrowdTraceSite.SurfaceStep:
                            case CrowdTraceSite.AirStep:
                                rig.World.Step(FixedDt);
                                break;
                            case CrowdTraceSite.PostDrainCollect:
                                // Previous Step scheduled delayed physics raycasts; CompletePendingPhysicsQueries drains & fires PostDrainCollect
                                rig.World.CompletePendingPhysicsQueries();
                                break;
                            case CrowdTraceSite.TransformSync:
                                rig.SyncAllTransforms(FixedDt);
                                break;
                        }

                        yield return null;
                        recordedUnityFrames.Add(Time.frameCount);
                    }
                }
                finally
                {
                    Profiler.enabled = false;
                    Profiler.enableBinaryLog = false;
                    Profiler.logFile = string.Empty;
                    Profiler.logFile = prevLog;
                    Profiler.enableBinaryLog = prevBin;
                    Profiler.enabled = prevEnabled;
                }

                pathC.StopAndRead(out pathCBytes, out pathCCount, out pathCWrapped);
            }

            // 5. Clock calibration (serial + real parallel 3-job overlap)
            var hz = Stopwatch.Frequency;
            var spinHalfMs = (int)Math.Max(1L, hz / 2000L);
            var serialABegin = Stopwatch.GetTimestamp();
            while (Stopwatch.GetTimestamp() < serialABegin + spinHalfMs)
            {
                Thread.SpinWait(8);
            }

            var serialAEnd = Stopwatch.GetTimestamp();
            var serialBBegin = Stopwatch.GetTimestamp();
            while (Stopwatch.GetTimestamp() < serialBBegin + spinHalfMs)
            {
                Thread.SpinWait(8);
            }

            var serialBEnd = Stopwatch.GetTimestamp();

            var spinParTicks = (int)Math.Max(1L, hz / 50L); // ~20ms to guarantee 3-way worker overlap
            using var parBegin0 = new NativeArray<long>(1, Allocator.TempJob);
            using var parEnd0 = new NativeArray<long>(1, Allocator.TempJob);
            using var parThread0 = new NativeArray<int>(1, Allocator.TempJob);
            using var parBegin1 = new NativeArray<long>(1, Allocator.TempJob);
            using var parEnd1 = new NativeArray<long>(1, Allocator.TempJob);
            using var parThread1 = new NativeArray<int>(1, Allocator.TempJob);
            using var parBegin2 = new NativeArray<long>(1, Allocator.TempJob);
            using var parEnd2 = new NativeArray<long>(1, Allocator.TempJob);
            using var parThread2 = new NativeArray<int>(1, Allocator.TempJob);
            var j0 = new CrowdTimedCalibrationJob
            {
                SpinTicks = spinParTicks,
                SlotIndex = 0,
                OutBeginTicks = parBegin0,
                OutEndTicks = parEnd0,
                OutThreadIds = parThread0,
            }.Schedule();
            var j1 = new CrowdTimedCalibrationJob
            {
                SpinTicks = spinParTicks,
                SlotIndex = 0,
                OutBeginTicks = parBegin1,
                OutEndTicks = parEnd1,
                OutThreadIds = parThread1,
            }.Schedule();
            var j2 = new CrowdTimedCalibrationJob
            {
                SpinTicks = spinParTicks,
                SlotIndex = 0,
                OutBeginTicks = parBegin2,
                OutEndTicks = parEnd2,
                OutThreadIds = parThread2,
            }.Schedule();
            JobHandle.ScheduleBatchedJobs();
            JobHandle.CombineDependencies(j0, j1, j2).Complete();

            // 6. Native calibration ledgers
            using var growLedger = new CrowdTrackedNativeLedger();
            var bGrow = growLedger.AllocateRaw(1L * 1024 * 1024, 16, CrowdMemoryOwner.Shared, out _);
            var bGrow2 = growLedger.GrowRaw(
                bGrow,
                1L * 1024 * 1024,
                2L * 1024 * 1024,
                16,
                CrowdMemoryOwner.Shared,
                out _
            );
            growLedger.FreeRaw(bGrow2);

            using var seqLedger = new CrowdTrackedNativeLedger();
            var s1 = seqLedger.AllocateRaw(40L * 1024 * 1024, 16, CrowdMemoryOwner.Ground, out _);
            seqLedger.FreeRaw(s1);
            var s2 = seqLedger.AllocateRaw(40L * 1024 * 1024, 16, CrowdMemoryOwner.Surface, out _);
            seqLedger.FreeRaw(s2);

            using var ovLedger = new CrowdTrackedNativeLedger();
            var o1 = ovLedger.AllocateRaw(40L * 1024 * 1024, 16, CrowdMemoryOwner.Ground, out _);
            var o2 = ovLedger.AllocateRaw(40L * 1024 * 1024, 16, CrowdMemoryOwner.Surface, out _);
            ovLedger.FreeRaw(o1);
            ovLedger.FreeRaw(o2);

            // Export raw calibration PlayMode JSON
            var sb = new StringBuilder(16384);
            sb.AppendLine("{");
            sb.AppendLine("  \"case_id\": \"M_CAL_SMALL_WORLD\",");
            sb.AppendLine($"  \"hz\": {hz},");
            sb.AppendLine($"  \"main_thread_id\": {sink.MainThreadId},");
            sb.AppendLine($"  \"path_c_wrapped\": {(pathCWrapped ? "true" : "false")},");
            sb.AppendLine($"  \"path_c_sample_count\": {pathCBytes.Length},");
            sb.AppendLine($"  \"raw_profile_path\": \"{Escape(rawProfilePath)}\",");

            sb.AppendLine("  \"zero_alloc_meta\": [");
            for (var i = 0; i < cfg.ZeroAllocLoops; i++)
            {
                var c = i + 1 < cfg.ZeroAllocLoops ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"index\": {i}, \"unity_frame\": {zeroFrames[i]}, \"span_id\": {zeroSpanIds[i]}, \"thread_bytes\": {zeroThreadBytes[i]}}}{c}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"single_probe_meta\": [");
            for (var i = 0; i < singleSizes.Length; i++)
            {
                var c = i + 1 < singleSizes.Length ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"requested_bytes\": {singleSizes[i]}, \"unity_frame\": {singleFrames[i]}, \"span_id\": {singleSpanIds[i]}, \"thread_bytes\": {singleThreadBytes[i]}}}{c}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"site_injection_meta\": [");
            for (var i = 0; i < injectionSites.Length; i++)
            {
                var st = sink.GetInjectionState(injectionSlots[i]);
                var c = i + 1 < injectionSites.Length ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"site\": \"{st.Site}\", \"span_id\": {st.SpanId}, \"payload_bytes\": {st.PayloadBytes}, \"fired_count\": {st.FiredCount}, \"unity_frame\": {injectionFrames[i]}, \"recorded_frame\": {st.Frame}, \"executed_thread_id\": {st.ExecutedThreadId}, \"executed_on_worker\": {(st.ExecutedOnWorker != 0 ? "true" : "false")}, \"begin_tick\": {st.BeginTick}, \"end_tick\": {st.EndTick}}}{c}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine(
                $"  \"gc_controls_meta\": {{\"background_only_frame\": {bgFrame}, \"background_span_id\": {bgSpanId}, \"delayed_job_before_harvest_frame\": {delayedBeforeFrame}, \"final_drain_only_frame\": {finalDrainFrame}}},"
            );

            sb.AppendLine("  \"path_c_samples\": [");
            for (var i = 0; i < pathCBytes.Length; i++)
            {
                var c = i + 1 < pathCBytes.Length ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"sample_index\": {i}, \"bytes\": {pathCBytes[i]}, \"count\": {pathCCount[i]}}}{c}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"recorded_unity_frames\": [" + string.Join(", ", recordedUnityFrames) + "],");

            sb.AppendLine("  \"clock_calibration\": {");
            sb.AppendLine($"    \"hz\": {hz},");
            sb.AppendLine($"    \"serial_a\": {{\"begin_tick\": {serialABegin}, \"end_tick\": {serialAEnd}}},");
            sb.AppendLine($"    \"serial_b\": {{\"begin_tick\": {serialBBegin}, \"end_tick\": {serialBEnd}}},");
            sb.AppendLine("    \"parallel_overlap_spans\": [");
            sb.AppendLine(
                $"      {{\"step_id\": 1, \"category\": \"Ground\", \"begin_tick\": {parBegin0[0]}, \"end_tick\": {parEnd0[0]}, \"thread_id\": {parThread0[0]}, \"executed\": true, \"is_reserved_only\": false}},"
            );
            sb.AppendLine(
                $"      {{\"step_id\": 1, \"category\": \"Surface\", \"begin_tick\": {parBegin1[0]}, \"end_tick\": {parEnd1[0]}, \"thread_id\": {parThread1[0]}, \"executed\": true, \"is_reserved_only\": false}},"
            );
            sb.AppendLine(
                $"      {{\"step_id\": 1, \"category\": \"Air\", \"begin_tick\": {parBegin2[0]}, \"end_tick\": {parEnd2[0]}, \"thread_id\": {parThread2[0]}, \"executed\": true, \"is_reserved_only\": false}}"
            );
            sb.AppendLine("    ]");
            sb.AppendLine("  },");

            AppendNativeLedgerJson(sb, "native_calibration_grow_1_to_2_mib", growLedger, trailingComma: true);
            AppendNativeLedgerJson(sb, "native_calibration_40_40_sequential", seqLedger, trailingComma: true);
            AppendNativeLedgerJson(sb, "native_calibration_40_40_overlap_negative", ovLedger, trailingComma: false);
            sb.AppendLine("}");

            var outJsonPath = Path.Combine(workDir, "cal_playmode_raw.json");
            File.WriteAllText(outJsonPath, sb.ToString(), new UTF8Encoding(false));

            Assert.That(pathCWrapped, Is.False, "Path-C recorder must not wrap");
            Assert.That(File.Exists(rawProfilePath), Is.True, $"Path-B raw profile missing: {rawProfilePath}");
            Assert.That(
                new FileInfo(rawProfilePath).Length,
                Is.GreaterThan(0L),
                "Path-B raw profile must be non-empty"
            );
            for (var i = 0; i < injectionSites.Length; i++)
            {
                var st = sink.GetInjectionState(injectionSlots[i]);
                Assert.That(st.FiredCount, Is.EqualTo(1), $"Injection site {st.Site} must fire exactly once");
            }

            if (tempMode && Directory.Exists(workDir))
            {
                Directory.Delete(workDir, true);
            }
        }

        private static void AppendNativeLedgerJson(
            StringBuilder sb,
            string key,
            CrowdTrackedNativeLedger ledger,
            bool trailingComma
        )
        {
            sb.AppendLine($"  \"{key}\": [");
            var events = ledger.GetEvents();
            for (var i = 0; i < events.Length; i++)
            {
                var e = events[i];
                var c = i + 1 < events.Length ? "," : string.Empty;
                var kindStr = e.Event == CrowdNativeEventKind.Alloc ? "alloc" : "free";
                sb.AppendLine(
                    $"    {{\"order\": {e.Order}, \"event\": \"{kindStr}\", \"owner\": \"{e.Owner}\", \"physical_id\": {e.PhysicalId}, \"bytes\": {e.Bytes}}}{c}"
                );
            }

            sb.AppendLine(trailingComma ? "  ]," : "  ]");
        }

        private static string Escape(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
