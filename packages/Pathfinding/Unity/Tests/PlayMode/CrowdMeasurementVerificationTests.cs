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
            using (var warmupSink = new CrowdMeasurementSink(2048, 256, 8192, 2048))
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
                var warmDelayed = warmupSink.ScheduleDelayedControlProbe(
                    16,
                    Time.frameCount,
                    out _,
                    out var warmFlowId
                );
                warmupSink.ReleaseDelayedControlGate(Time.frameCount);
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

                warmupSink.CompleteDelayedControlProbe(warmDelayed, warmFlowId);
                warmupRig.World.CompletePendingPhysicsQueries();
            }

            using var rig = CrowdPlayModeWorldRig.CreateSmallCalibrationWorld(cfg.SmallWorldSeed);
            using var sink = new CrowdMeasurementSink(8192, 512, 32768, 4096);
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
            uint delayedFlowId;
            int finalDrainFrame;
            int finalDrainSlot;
            long sessionBeginSpanId = 0L;
            long sessionEndSpanId = 0L;

            var recordedUnityFrames = new List<int>(128);
            var prevEnabled = Profiler.enabled;
            var prevBin = Profiler.enableBinaryLog;
            var prevLog = Profiler.logFile;
            var prevCallstacks = Profiler.enableAllocationCallstacks;

            long[] pathCBytes;
            long[] pathCCount;
            bool pathCWrapped;
            int pathCCapacity;
            var pathAAvailable = CrowdPathABoundaryCapture.IsAvailable();
            var pathAConnectNativeFrame = -1L;
            var pathADisconnectNativeFrame = -1L;
            var pathAEvents = new List<CrowdPathAEventRow>();
            var pathAOverflow = 0;

            if (pathAAvailable)
            {
                CrowdPathABoundaryCapture.Start();
            }

            // Allow one clean frame before connecting profiler so Path-A covers connect frame from start
            yield return null;
            if (pathAAvailable)
            {
                pathAConnectNativeFrame = CrowdPathABoundaryCapture.GetNativeFrameIndex();
            }

            using (var pathC = new PathCFrameCapture(512))
            {
                pathCCapacity = pathC.Capacity;
                Assert.That(pathC.Valid, Is.True, "Path-C ProfilerRecorder must be valid");
                try
                {
                    Profiler.enableAllocationCallstacks = true;
                    Profiler.logFile = rawProfilePath;
                    Profiler.enableBinaryLog = true;
                    Profiler.enabled = true;
                    yield return null;
                    recordedUnityFrames.Add(Time.frameCount);

                    sessionBeginSpanId = sink.NextSpanId();
                    CrowdMeasurementMarkers.BeginWithSpanId(
                        CrowdMeasurementMarkers.SessionBeginMarker,
                        sessionBeginSpanId
                    );
                    CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.SessionBeginMarker);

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

                    // 3b. delayed_job_before_harvest: schedule in frame N, gate-hold execution until frame N+1 with real flow edge
                    delayedScheduleFrame = Time.frameCount;
                    var delayedHandle = sink.ScheduleDelayedControlProbe(
                        cfg.InjectionPayloadBytes,
                        delayedScheduleFrame,
                        out _,
                        out delayedFlowId
                    );
                    rig.World.Step(FixedDt);
                    yield return null;
                    recordedUnityFrames.Add(Time.frameCount);

                    delayedHarvestFrame = Time.frameCount;
                    sink.ReleaseDelayedControlGate(delayedHarvestFrame);
                    sink.CompleteDelayedControlProbe(delayedHandle, delayedFlowId);
                    yield return null;
                    recordedUnityFrames.Add(Time.frameCount);

                    // 4. 7-site controlled 64 B injection (one site per frame)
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

                    // 3c. final_drain_only: run final step to enqueue delayed physics raycasts, then drain at the very end of the recorded sequence
                    rig.World.Step(FixedDt);
                    yield return null;
                    recordedUnityFrames.Add(Time.frameCount);

                    finalDrainSlot = sink.ArmInjection(
                        CrowdTraceSite.FinalDrainControl,
                        cfg.InjectionPayloadBytes,
                        targetStepId: 0L
                    );
                    finalDrainFrame = Time.frameCount;
                    rig.World.CompletePendingPhysicsQueries();

                    sessionEndSpanId = sink.NextSpanId();
                    CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.SessionEndMarker, sessionEndSpanId);
                    CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.SessionEndMarker);

                    yield return null;
                    recordedUnityFrames.Add(Time.frameCount);
                }
                finally
                {
                    if (pathAAvailable)
                    {
                        pathADisconnectNativeFrame = CrowdPathABoundaryCapture.GetNativeFrameIndex();
                    }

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

            if (pathAAvailable)
            {
                // Complete the disconnect frame so Path-A records its full boundary interval
                yield return null;
                CrowdPathABoundaryCapture.Stop();
                pathAOverflow = CrowdPathABoundaryCapture.GetOverflowCount();
                pathAEvents = CrowdPathABoundaryCapture.ReadEvents();
            }

            // 5. Clock / worker calibration control (NO Ground/Surface/Air labels; pure clock/worker proof)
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

            var spinParTicks = (int)Math.Max(1L, hz / 50L); // ~20ms to test 3 distinct worker clocks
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
            Thread.Sleep(5);
            JobHandle.CombineDependencies(j0, j1, j2).Complete();

            // 6. Native calibration ledgers with ticks, alias control, and independent safepoint snapshots
            using var growLedger = new CrowdTrackedNativeLedger();
            var bGrow = growLedger.AllocateRaw(1L * 1024 * 1024, 16, CrowdMemoryOwner.Shared, out _);
            growLedger.CaptureIndependentSnapshot();
            var bGrow2 = growLedger.GrowRaw(
                bGrow,
                1L * 1024 * 1024,
                2L * 1024 * 1024,
                16,
                CrowdMemoryOwner.Shared,
                out _
            );
            growLedger.CaptureIndependentSnapshot();
            growLedger.FreeRaw(bGrow2);
            growLedger.CaptureIndependentSnapshot();

            using var aliasLedger = new CrowdTrackedNativeLedger();
            var parentPtr = aliasLedger.AllocateRaw(16L * 1024 * 1024, 16, CrowdMemoryOwner.Shared, out var parentPid);
            aliasLedger.CaptureIndependentSnapshot();
            var alias1 = aliasLedger.AddAliasReference(parentPid, CrowdMemoryOwner.ChildAlias);
            var alias2 = aliasLedger.AddAliasReference(parentPid, CrowdMemoryOwner.ChildAlias);
            aliasLedger.CaptureIndependentSnapshot();
            aliasLedger.RemoveAliasReference(alias1);
            aliasLedger.RemoveAliasReference(alias2);
            aliasLedger.CaptureIndependentSnapshot();
            aliasLedger.FreeRaw(parentPtr);
            aliasLedger.CaptureIndependentSnapshot();

            using var seqLedger = new CrowdTrackedNativeLedger();
            var s1 = seqLedger.AllocateRaw(40L * 1024 * 1024, 16, CrowdMemoryOwner.Ground, out _);
            seqLedger.CaptureIndependentSnapshot();
            seqLedger.FreeRaw(s1);
            seqLedger.CaptureIndependentSnapshot();
            var s2 = seqLedger.AllocateRaw(40L * 1024 * 1024, 16, CrowdMemoryOwner.Surface, out _);
            seqLedger.CaptureIndependentSnapshot();
            seqLedger.FreeRaw(s2);
            seqLedger.CaptureIndependentSnapshot();

            using var ovLedger = new CrowdTrackedNativeLedger();
            var o1 = ovLedger.AllocateRaw(40L * 1024 * 1024, 16, CrowdMemoryOwner.Ground, out _);
            var o2 = ovLedger.AllocateRaw(40L * 1024 * 1024, 16, CrowdMemoryOwner.Surface, out _);
            ovLedger.CaptureIndependentSnapshot();
            ovLedger.FreeRaw(o1);
            ovLedger.FreeRaw(o2);
            ovLedger.CaptureIndependentSnapshot();

            Assert.That(File.Exists(rawProfilePath), Is.True, $"Path-B raw profile missing: {rawProfilePath}");
            var rawProfileSha256 = CrowdMeasurementIdentityUtility.ComputeFileSha256(rawProfilePath);

            var delayedState = sink.GetDelayedControlState();
            var finalDrainState = sink.GetInjectionState(finalDrainSlot);

            var runId = Environment.GetEnvironmentVariable("CROWD_RUN_ID") ?? "local-cal-run";
            var bootId = CrowdMeasurementIdentityUtility.DeriveRuntimeBootId();
            var candidateSha = Environment.GetEnvironmentVariable("CROWD_CANDIDATE_SHA") ?? "unknown";
            var configSha = Environment.GetEnvironmentVariable("CROWD_CONFIG_SHA256") ?? "unknown";
            var comparisonSet = Environment.GetEnvironmentVariable("CROWD_COMPARISON_SET") ?? "local-cal";
            var scheduledStr = Environment.GetEnvironmentVariable("CROWD_SCHEDULED_COUNT") ?? "1";
            var scheduledCount = int.TryParse(scheduledStr, out var parsedSched) ? parsedSched : 1;
            var trialStr = Environment.GetEnvironmentVariable("CROWD_TRIAL") ?? "1";
            var trial = int.TryParse(trialStr, out var parsedTrial) ? parsedTrial : 1;
            var burstVersion = CrowdMeasurementIdentityUtility.ReadBurstVersionFromLock();
            var systemLoad = CrowdMeasurementIdentityUtility.ReadSystemLoadAvg();
            var actualInputId = CrowdMeasurementIdentityUtility.ComputeWorldInputId(
                rig,
                cfg.SmallGoalCount,
                cfg.SmallWorldSeed,
                "SMALL64"
            );

            var sb = new StringBuilder(65536);
            sb.AppendLine("{");
            sb.AppendLine("  \"case_id\": \"M_CAL_SMALL_WORLD\",");
            sb.AppendLine("  \"identity\": {");
            sb.AppendLine($"    \"run_id\": \"{Escape(runId)}\",");
            sb.AppendLine($"    \"boot_id\": \"{Escape(bootId)}\",");
            sb.AppendLine($"    \"candidate_sha\": \"{Escape(candidateSha)}\",");
            sb.AppendLine($"    \"config_sha256\": \"{Escape(configSha)}\",");
            sb.AppendLine($"    \"comparison_set\": \"{Escape(comparisonSet)}\",");
            sb.AppendLine($"    \"scheduled_count\": {scheduledCount},");
            sb.AppendLine("    \"case_id\": \"M_CAL_SMALL_WORLD\",");
            sb.AppendLine($"    \"trial\": {trial},");
            sb.AppendLine($"    \"seed\": {cfg.SmallWorldSeed},");
            sb.AppendLine($"    \"actual_input_id\": \"{Escape(actualInputId)}\"");
            sb.AppendLine("  },");
            sb.AppendLine("  \"environment\": {");
            sb.AppendLine($"    \"unity_version\": \"{Escape(Application.unityVersion)}\",");
            sb.AppendLine(
                $"    \"burst_enabled\": {(BurstCompiler.Options.EnableBurstCompilation ? "true" : "false")},"
            );
            sb.AppendLine($"    \"burst_version\": \"{Escape(burstVersion)}\",");
            sb.AppendLine($"    \"safety_checks\": {(JobsUtility.JobDebuggerEnabled ? "true" : "false")},");
            sb.AppendLine($"    \"job_worker_count\": {JobsUtility.JobWorkerCount},");
            sb.AppendLine($"    \"cpu_model\": \"{Escape(SystemInfo.processorType)}\",");
            sb.AppendLine($"    \"cpu_logical_cores\": {SystemInfo.processorCount},");
            sb.AppendLine($"    \"system_load\": \"{Escape(systemLoad)}\",");
            sb.AppendLine($"    \"os\": \"{Escape(SystemInfo.operatingSystem)}\"");
            sb.AppendLine("  },");
            sb.AppendLine($"  \"hz\": {hz},");
            sb.AppendLine($"  \"main_thread_id\": {sink.MainThreadId},");
            sb.AppendLine($"  \"session_begin_span_id\": {sessionBeginSpanId},");
            sb.AppendLine($"  \"session_end_span_id\": {sessionEndSpanId},");
            sb.AppendLine($"  \"path_c_capacity\": {pathCCapacity},");
            sb.AppendLine($"  \"path_c_wrapped\": {(pathCWrapped ? "true" : "false")},");
            sb.AppendLine($"  \"path_c_sample_count\": {pathCBytes.Length},");
            sb.AppendLine($"  \"raw_profile_path\": \"{Escape(rawProfilePath)}\",");
            sb.AppendLine($"  \"raw_profile_sha256\": \"{Escape(rawProfileSha256)}\",");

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
                    $"    {{\"site\": \"{st.Site}\", \"span_id\": {st.SpanId}, \"flow_id\": {st.FlowId}, \"payload_bytes\": {st.PayloadBytes}, \"fired_count\": {st.FiredCount}, \"unity_frame\": {injectionFrames[i]}, \"schedule_frame\": {st.ScheduleFrame}, \"executed_frame\": {st.ExecutedFrame}, \"executed_thread_id\": {st.ExecutedThreadId}, \"begin_tick\": {st.BeginTick}, \"end_tick\": {st.EndTick}}}{c}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"gc_controls_meta\": {");
            sb.AppendLine(
                $"    \"background_only\": {{\"unity_frame\": {bgFrame}, \"span_id\": {bgSpanId}, \"payload_bytes\": 128}},"
            );
            sb.AppendLine(
                $"    \"delayed_job_before_harvest\": {{\"schedule_unity_frame\": {delayedScheduleFrame}, \"harvest_unity_frame\": {delayedHarvestFrame}, \"executed_unity_frame\": {delayedState.ExecutedFrame}, \"span_id\": {delayedState.SpanId}, \"flow_id\": {delayedFlowId}, \"payload_bytes\": {delayedState.PayloadBytes}, \"fired_count\": {delayedState.FiredCount}, \"executed_thread_id\": {delayedState.ExecutedThreadId}, \"begin_tick\": {delayedState.BeginTick}, \"end_tick\": {delayedState.EndTick}}},"
            );
            sb.AppendLine(
                $"    \"final_drain_only\": {{\"unity_frame\": {finalDrainFrame}, \"span_id\": {finalDrainState.SpanId}, \"flow_id\": {finalDrainState.FlowId}, \"payload_bytes\": {finalDrainState.PayloadBytes}, \"fired_count\": {finalDrainState.FiredCount}, \"executed_thread_id\": {finalDrainState.ExecutedThreadId}, \"begin_tick\": {finalDrainState.BeginTick}, \"end_tick\": {finalDrainState.EndTick}}}"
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

            // Path-A boundary supplement (Linux Editor only, connect & disconnect boundary frames)
            var pathABoundaryRows = new List<CrowdPathAEventRow>();
            long pathAConnectCount = 0;
            long pathAConnectBytes = 0;
            long pathADisconnectCount = 0;
            long pathADisconnectBytes = 0;
            for (var i = 0; i < pathAEvents.Count; i++)
            {
                var row = pathAEvents[i];
                if (row.Frame == pathAConnectNativeFrame || row.Frame == pathADisconnectNativeFrame)
                {
                    pathABoundaryRows.Add(row);
                    if (row.Frame == pathAConnectNativeFrame)
                    {
                        pathAConnectCount++;
                        pathAConnectBytes += row.Bytes;
                    }
                    else
                    {
                        pathADisconnectCount++;
                        pathADisconnectBytes += row.Bytes;
                    }
                }
            }

            sb.AppendLine("  \"path_a_boundary\": {");
            sb.AppendLine($"    \"available\": {(pathAAvailable ? "true" : "false")},");
            sb.AppendLine($"    \"overflow_count\": {pathAOverflow},");
            sb.AppendLine($"    \"total_captured_events\": {pathAEvents.Count},");
            sb.AppendLine($"    \"connect_native_frame\": {pathAConnectNativeFrame},");
            sb.AppendLine($"    \"disconnect_native_frame\": {pathADisconnectNativeFrame},");
            sb.AppendLine($"    \"connect_frame_count\": {pathAConnectCount},");
            sb.AppendLine($"    \"connect_frame_bytes\": {pathAConnectBytes},");
            sb.AppendLine($"    \"disconnect_frame_count\": {pathADisconnectCount},");
            sb.AppendLine($"    \"disconnect_frame_bytes\": {pathADisconnectBytes},");
            sb.AppendLine("    \"boundary_events\": [");
            for (var i = 0; i < pathABoundaryRows.Count; i++)
            {
                var row = pathABoundaryRows[i];
                var c = i + 1 < pathABoundaryRows.Count ? "," : string.Empty;
                var mkEsc = (row.TopMarker ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
                sb.AppendLine(
                    $"      {{\"native_frame\": {row.Frame}, \"timestamp_ns\": {row.TimestampNs}, \"thread_id\": {row.ThreadId}, \"bytes\": {row.Bytes}, \"in_target\": {(row.InTarget ? "true" : "false")}, \"top_marker\": \"{mkEsc}\"}}{c}"
                );
            }

            sb.AppendLine("    ]");
            sb.AppendLine("  },");

            sb.AppendLine("  \"clock_calibration\": {");
            sb.AppendLine($"    \"hz\": {hz},");
            sb.AppendLine($"    \"main_thread_id\": {sink.MainThreadId},");
            sb.AppendLine($"    \"serial_a\": {{\"begin_tick\": {serialABegin}, \"end_tick\": {serialAEnd}}},");
            sb.AppendLine($"    \"serial_b\": {{\"begin_tick\": {serialBBegin}, \"end_tick\": {serialBEnd}}},");
            sb.AppendLine("    \"clock_worker_control\": [");
            sb.AppendLine(
                $"      {{\"job_name\": \"CrowdTimedCalibrationJob\", \"worker_slot\": 0, \"begin_tick\": {parBegin0[0]}, \"end_tick\": {parEnd0[0]}, \"thread_id\": {parThread0[0]}, \"main_thread_id\": {sink.MainThreadId}}},"
            );
            sb.AppendLine(
                $"      {{\"job_name\": \"CrowdTimedCalibrationJob\", \"worker_slot\": 1, \"begin_tick\": {parBegin1[0]}, \"end_tick\": {parEnd1[0]}, \"thread_id\": {parThread1[0]}, \"main_thread_id\": {sink.MainThreadId}}},"
            );
            sb.AppendLine(
                $"      {{\"job_name\": \"CrowdTimedCalibrationJob\", \"worker_slot\": 2, \"begin_tick\": {parBegin2[0]}, \"end_tick\": {parEnd2[0]}, \"thread_id\": {parThread2[0]}, \"main_thread_id\": {sink.MainThreadId}}}"
            );
            sb.AppendLine("    ]");
            sb.AppendLine("  },");

            AppendNativeLedgerJson(sb, "native_calibration_grow_1_to_2_mib", growLedger, trailingComma: true);
            AppendNativeLedgerJson(sb, "native_calibration_alias_control", aliasLedger, trailingComma: true);
            AppendNativeLedgerJson(sb, "native_calibration_40_40_sequential", seqLedger, trailingComma: true);
            AppendNativeLedgerJson(sb, "native_calibration_40_40_overlap_negative", ovLedger, trailingComma: false);
            sb.AppendLine("}");

            var outJsonPath = Path.Combine(workDir, "cal_playmode_raw.json");
            File.WriteAllText(outJsonPath, sb.ToString(), new UTF8Encoding(false));

            Assert.That(pathCWrapped, Is.False, "Path-C recorder must not wrap");
            Assert.That(
                new FileInfo(rawProfilePath).Length,
                Is.GreaterThan(0L),
                "Path-B raw profile must be non-empty"
            );
            Assert.That(delayedState.FiredCount, Is.EqualTo(1), "Delayed control probe must fire once");
            Assert.That(
                delayedState.ExecutedFrame,
                Is.GreaterThan(delayedScheduleFrame),
                "Delayed control probe must execute in a later frame than scheduling"
            );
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
            sb.AppendLine($"  \"{key}\": {{");
            sb.AppendLine($"    \"hz\": {ledger.Frequency},");
            sb.AppendLine("    \"events\": [");
            var events = ledger.GetEvents();
            for (var i = 0; i < events.Length; i++)
            {
                var e = events[i];
                var c = i + 1 < events.Length ? "," : string.Empty;
                var kindStr = e.Event switch
                {
                    CrowdNativeEventKind.Alloc => "alloc",
                    CrowdNativeEventKind.Free => "free",
                    CrowdNativeEventKind.AliasAdd => "alias_add",
                    CrowdNativeEventKind.AliasRemove => "alias_remove",
                    _ => "unknown",
                };
                sb.AppendLine(
                    $"      {{\"order\": {e.Order}, \"tick\": {e.Tick}, \"event\": \"{kindStr}\", \"owner\": \"{e.Owner}\", \"physical_id\": {e.PhysicalId}, \"bytes\": {e.Bytes}}}{c}"
                );
            }

            sb.AppendLine("    ],");
            sb.AppendLine("    \"snapshots\": [");
            var snaps = ledger.GetSnapshots();
            for (var i = 0; i < snaps.Length; i++)
            {
                var sn = snaps[i];
                var c = i + 1 < snaps.Length ? "," : string.Empty;
                var idsStr =
                    sn.ActivePhysicalIds != null && sn.ActivePhysicalIds.Length > 0
                        ? string.Join(", ", sn.ActivePhysicalIds)
                        : string.Empty;
                sb.AppendLine(
                    $"      {{\"order\": {sn.Order}, \"tick\": {sn.Tick}, \"active_block_count\": {sn.ActiveBlockCount}, \"active_alias_count\": {sn.ActiveAliasCount}, \"total_bytes\": {sn.TotalBytes}, \"shared_bytes\": {sn.SharedBytes}, \"ground_bytes\": {sn.GroundBytes}, \"surface_bytes\": {sn.SurfaceBytes}, \"air_bytes\": {sn.AirBytes}, \"calibration_bytes\": {sn.CalibrationBytes}, \"active_physical_ids\": [{idsStr}]}}{c}"
                );
            }

            sb.AppendLine("    ]");
            sb.AppendLine(trailingComma ? "  }," : "  }");
        }

        private static string Escape(string s)
        {
            return (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
