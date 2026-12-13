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
using Unity.Jobs.LowLevel.Unsafe;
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

            // Separate throwaway warmup world to finish all Burst JIT & static initialization before profiling
            using (var warmupRig = CrowdPlayModeWorldRig.CreateSmallCalibrationWorld(cfg.SmallWorldSeed))
            using (var warmupSink = new CrowdMeasurementSink(2048, 512, 256))
            {
                warmupRig.World.AttachMeasurementSink(warmupSink);
                warmupSink.ArmInjection(CrowdTraceSite.Warmup, 16, targetStepId: 0L);
                warmupSink.ArmInjection(CrowdTraceSite.DestructionApply, 16, targetStepId: 0L);
                warmupSink.ArmInjection(CrowdTraceSite.GroundStep, 16, targetStepId: 0L);
                warmupSink.ArmInjection(CrowdTraceSite.SurfaceStep, 16, targetStepId: 0L);
                warmupSink.ArmInjection(CrowdTraceSite.AirStep, 16, targetStepId: 0L);
                warmupSink.ArmInjection(CrowdTraceSite.PostDrainCollect, 16, targetStepId: 0L);
                warmupSink.ArmInjection(CrowdTraceSite.FinalDrainControl, 16, targetStepId: 0L);
                warmupSink.ArmInjection(CrowdTraceSite.TransformSync, 16, targetStepId: 0L);
                var warmDelayed = warmupSink.ScheduleDelayedControlProbe(16, Time.frameCount, out _);
                warmupRig.UpdateMovingGoals(0, cfg.SmallGoalCount);
                warmupRig.World.ApplyBoxDestructionImmediate(
                    new Vector3(20f, 1f, 20f),
                    new Vector3(24f, 4f, 24f),
                    solid: false
                );
                for (var w = 0; w < 3; w++)
                {
                    warmupRig.UpdateMovingGoals(w, cfg.SmallGoalCount);
                    warmupRig.World.Step(FixedDt);
                    warmupRig.SyncAllTransforms(FixedDt);
                }

                warmDelayed.Complete();
                warmupRig.World.CompletePendingPhysicsQueries();
            }

            using var rig = CrowdPlayModeWorldRig.CreateSmallCalibrationWorld(cfg.SmallWorldSeed);
            using var sink = new CrowdMeasurementSink(8192, 2048, 512);
            rig.World.AttachMeasurementSink(sink);

            // Brief steady warmup on the measured world (including one destruction enqueue+drain so internal queues are in steady state)
            rig.World.ApplyBoxDestructionImmediate(new Vector3(12f, 1f, 12f), new Vector3(14f, 3f, 14f), solid: false);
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
            int delayedScheduleFrame;
            int delayedHarvestFrame;
            int delayedSlot;
            int finalDrainFrame;
            int finalDrainSlot;

            var recordedUnityFrames = new List<int>(128);
            var prevEnabled = Profiler.enabled;
            var prevBin = Profiler.enableBinaryLog;
            var prevLog = Profiler.logFile;
            var prevCallstacks = Profiler.enableAllocationCallstacks;

            long[] pathCBytes;
            long[] pathCCount;
            bool pathCWrapped;

            // Allow one frame after throwaway warmup before enabling profiler
            yield return null;

            using (var pathC = new PathCFrameCapture(512))
            {
                Assert.That(pathC.Valid, Is.True, "Path-C ProfilerRecorder must be valid");
                try
                {
                    Profiler.enableAllocationCallstacks = true;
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

                    // 3. Non-vacuous GC controls:
                    // 3a. background_only: known 128 B allocation under Crowd.BackgroundProbe
                    bgSpanId = sink.NextSpanId();
                    bgFrame = Time.frameCount;
                    CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.BackgroundProbeMarker, bgSpanId);
                    var bgBuf = new byte[128];
                    bgBuf[0] = 3;
                    GC.KeepAlive(bgBuf);
                    CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.BackgroundProbeMarker);
                    yield return null;
                    recordedUnityFrames.Add(Time.frameCount);

                    // 3b. delayed_job_before_harvest: schedule known 64 B worker allocation without completing until next frame
                    delayedScheduleFrame = Time.frameCount;
                    var delayedHandle = sink.ScheduleDelayedControlProbe(
                        cfg.InjectionPayloadBytes,
                        delayedScheduleFrame,
                        out delayedSlot
                    );
                    rig.World.Step(FixedDt);
                    yield return null;
                    recordedUnityFrames.Add(Time.frameCount);

                    delayedHarvestFrame = Time.frameCount;
                    delayedHandle.Complete();

                    // 3c. final_drain_only: arm known 64 B allocation inside final CompletePendingPhysicsQueries drain
                    finalDrainSlot = sink.ArmInjection(
                        CrowdTraceSite.FinalDrainControl,
                        cfg.InjectionPayloadBytes,
                        targetStepId: 0L
                    );
                    finalDrainFrame = Time.frameCount;
                    rig.World.CompletePendingPhysicsQueries();
                    yield return null;
                    recordedUnityFrames.Add(Time.frameCount);

                    // 4. 7-site controlled 64 B injection (one site per frame; DestructionApply last)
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
                    Profiler.enableAllocationCallstacks = prevCallstacks;
                    Profiler.enabled = prevEnabled;
                }

                pathC.StopAndRead(out pathCBytes, out pathCCount, out pathCWrapped);
            }

            // 5. Clock calibration (serial + real parallel 3-worker job overlap)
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

            var spinParTicks = (int)Math.Max(1L, hz / 50L); // ~20ms to guarantee 3 distinct workers overlap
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
            // Sleep briefly on main thread so workers pick up all 3 jobs rather than main thread stealing one
            Thread.Sleep(5);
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

            var delayedState = sink.GetDelayedControlState();
            var finalDrainState = sink.GetInjectionState(finalDrainSlot);

            var runId = Environment.GetEnvironmentVariable("CROWD_RUN_ID") ?? "local-cal-run";
            var bootId = Environment.GetEnvironmentVariable("CROWD_BOOT_ID")
                ?? $"unity-{Process.GetCurrentProcess().Id}-{Stopwatch.GetTimestamp()}";
            var candidateSha = Environment.GetEnvironmentVariable("CROWD_CANDIDATE_SHA") ?? "unknown";
            var configSha = Environment.GetEnvironmentVariable("CROWD_CONFIG_SHA256") ?? "unknown";
            var trialStr = Environment.GetEnvironmentVariable("CROWD_TRIAL") ?? "1";
            var trial = int.TryParse(trialStr, out var parsedTrial) ? parsedTrial : 1;

            // Export raw calibration PlayMode JSON
            var sb = new StringBuilder(32768);
            sb.AppendLine("{");
            sb.AppendLine("  \"case_id\": \"M_CAL_SMALL_WORLD\",");
            sb.AppendLine("  \"identity\": {");
            sb.AppendLine($"    \"run_id\": \"{Escape(runId)}\",");
            sb.AppendLine($"    \"boot_id\": \"{Escape(bootId)}\",");
            sb.AppendLine($"    \"candidate_sha\": \"{Escape(candidateSha)}\",");
            sb.AppendLine($"    \"config_sha256\": \"{Escape(configSha)}\",");
            sb.AppendLine("    \"case_id\": \"M_CAL_SMALL_WORLD\",");
            sb.AppendLine($"    \"trial\": {trial},");
            sb.AppendLine($"    \"seed\": {cfg.SmallWorldSeed},");
            sb.AppendLine("    \"actual_input_id\": \"SMALL_64x32x64_1.0m_32G_32S_32A_G4\"");
            sb.AppendLine("  },");
            sb.AppendLine("  \"environment\": {");
            sb.AppendLine($"    \"unity_version\": \"{Escape(Application.unityVersion)}\",");
            sb.AppendLine(
                $"    \"burst_enabled\": {(BurstCompiler.Options.EnableBurstCompilation ? "true" : "false")},"
            );
            sb.AppendLine($"    \"safety_checks\": {(JobsUtility.JobDebuggerEnabled ? "true" : "false")},");
            sb.AppendLine($"    \"job_worker_count\": {JobsUtility.JobWorkerCount},");
            sb.AppendLine($"    \"cpu_model\": \"{Escape(SystemInfo.processorType)}\",");
            sb.AppendLine($"    \"cpu_logical_cores\": {SystemInfo.processorCount},");
            sb.AppendLine($"    \"os\": \"{Escape(SystemInfo.operatingSystem)}\"");
            sb.AppendLine("  },");
            sb.AppendLine($"  \"hz\": {hz},");
            sb.AppendLine($"  \"main_thread_id\": {sink.MainThreadId},");
            sb.AppendLine($"  \"path_c_wrapped\": {(pathCWrapped ? "true" : "false")},");
            sb.AppendLine($"  \"path_c_sample_count\": {pathCBytes.Length},");
            sb.AppendLine("  \"measured_profiler_frame_first\": 1,");
            sb.AppendLine($"  \"measured_profiler_frame_last\": {Math.Max(1, recordedUnityFrames.Count - 1)},");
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
            sb.AppendLine("  \"gc_controls_meta\": {");
            sb.AppendLine(
                $"    \"background_only\": {{\"unity_frame\": {bgFrame}, \"span_id\": {bgSpanId}, \"payload_bytes\": 128}},"
            );
            sb.AppendLine(
                $"    \"delayed_job_before_harvest\": {{\"schedule_unity_frame\": {delayedScheduleFrame}, \"harvest_unity_frame\": {delayedHarvestFrame}, \"span_id\": {delayedState.SpanId}, \"payload_bytes\": {delayedState.PayloadBytes}, \"fired_count\": {delayedState.FiredCount}, \"executed_thread_id\": {delayedState.ExecutedThreadId}, \"executed_on_worker\": {(delayedState.ExecutedOnWorker != 0 ? "true" : "false")}}},"
            );
            sb.AppendLine(
                $"    \"final_drain_only\": {{\"unity_frame\": {finalDrainFrame}, \"span_id\": {finalDrainState.SpanId}, \"payload_bytes\": {finalDrainState.PayloadBytes}, \"fired_count\": {finalDrainState.FiredCount}, \"executed_thread_id\": {finalDrainState.ExecutedThreadId}, \"executed_on_worker\": {(finalDrainState.ExecutedOnWorker != 0 ? "true" : "false")}}}"
            );
            sb.AppendLine("  },");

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
            sb.AppendLine($"    \"main_thread_id\": {sink.MainThreadId},");
            sb.AppendLine($"    \"serial_a\": {{\"begin_tick\": {serialABegin}, \"end_tick\": {serialAEnd}}},");
            sb.AppendLine($"    \"serial_b\": {{\"begin_tick\": {serialBBegin}, \"end_tick\": {serialBEnd}}},");
            sb.AppendLine("    \"parallel_overlap_spans\": [");
            sb.AppendLine(
                $"      {{\"step_id\": 1, \"category\": \"Ground\", \"begin_tick\": {parBegin0[0]}, \"end_tick\": {parEnd0[0]}, \"thread_id\": {parThread0[0]}, \"main_thread_id\": {sink.MainThreadId}, \"executed_on_worker\": {(parThread0[0] != sink.MainThreadId ? "true" : "false")}, \"executed\": true, \"is_actual_job\": true, \"is_reserved_only\": false}},"
            );
            sb.AppendLine(
                $"      {{\"step_id\": 1, \"category\": \"Surface\", \"begin_tick\": {parBegin1[0]}, \"end_tick\": {parEnd1[0]}, \"thread_id\": {parThread1[0]}, \"main_thread_id\": {sink.MainThreadId}, \"executed_on_worker\": {(parThread1[0] != sink.MainThreadId ? "true" : "false")}, \"executed\": true, \"is_actual_job\": true, \"is_reserved_only\": false}},"
            );
            sb.AppendLine(
                $"      {{\"step_id\": 1, \"category\": \"Air\", \"begin_tick\": {parBegin2[0]}, \"end_tick\": {parEnd2[0]}, \"thread_id\": {parThread2[0]}, \"main_thread_id\": {sink.MainThreadId}, \"executed_on_worker\": {(parThread2[0] != sink.MainThreadId ? "true" : "false")}, \"executed\": true, \"is_actual_job\": true, \"is_reserved_only\": false}}"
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
            Assert.That(delayedState.FiredCount, Is.EqualTo(1), "Delayed control probe must fire once");
            Assert.That(finalDrainState.FiredCount, Is.EqualTo(1), "Final drain control probe must fire once");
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
            return (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
