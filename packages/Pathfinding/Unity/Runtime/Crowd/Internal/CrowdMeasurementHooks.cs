using System;
using System.Diagnostics;
using System.Threading;
using Unity.Collections;
using Unity.Jobs;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using Unity.Profiling.LowLevel.Unsafe;

namespace UnityKits.Pathfinding.Crowd.Internal
{
    internal enum CrowdTraceCategory : byte
    {
        None = 0,
        Outer = 1,
        Shared = 2,
        Destruction = 3,
        Ground = 4,
        Surface = 5,
        Air = 6,
        Sync = 7,
        TransformSync = 8,
        Drain = 9,
        Calibration = 10,
    }

    internal enum CrowdTraceSite : byte
    {
        None = 0,
        Warmup = 1,
        DestructionApply = 2,
        GroundStep = 3,
        SurfaceStep = 4,
        AirStep = 5,
        PostDrainCollect = 6,
        TransformSync = 7,
        StepOuter = 8,
        StepShared = 9,
        StepDestruction = 10,
        StepGround = 11,
        StepSurface = 12,
        StepAir = 13,
        StepSync = 14,
        StepDrain = 15,
        DelayedControl = 16,
        FinalDrainControl = 17,
        GroundFieldUpdate = 18,
        SurfaceRayCollect = 19,
        SurfaceFieldUpdate = 20,
        AirQueryQueue = 21,
    }

    internal struct CrowdMeasurementSpanRow
    {
        public int WorldId;
        public long StepId;
        public int Frame;
        public long SpanId;
        public CrowdTraceCategory Category;
        public CrowdTraceSite Site;
        public long BeginTick;
        public long EndTick;
        public long Hz;
        public int ThreadId;
        public int Count;
    }

    internal struct CrowdResourceFactRow
    {
        public long StepId;
        public int Frame;
        public long SharedBytes;
        public long GroundBytes;
        public long SurfaceBytes;
        public long AirBytes;
        public long TotalBytes;
        public long PeakTotalBytes;
        public int GroundActiveTiles;
        public int SurfaceActiveChunks;
        public int GroundLruEvictions;
        public int SurfaceLruEvictions;
    }

    internal struct CrowdSyncFactRow
    {
        public long StepId;
        public int Frame;
        public long SpanId;
        public LocomotionMode Mode;
        public int ExpectedAgentCount;
        public int SyncedAgentCount;
        public int TransformArrayLength;
        public int BindingStartOffset;
        public int BindingCount;
        public long BeginTick;
        public long EndTick;
        public long Hz;
        public int ThreadId;
    }

    internal struct CrowdSyncBindingRow
    {
        public long AgentId;
        public int LocalIndex;
        public int ActualTransformId;
    }

    internal struct CrowdGoalRankRow
    {
        public long StepId;
        public int Rank;
        public int GoalId;
        public byte Priority;
    }

    internal struct CrowdGoalConsumptionRow
    {
        public long StepId;
        public long AgentId;
        public LocomotionMode Mode;
        public int RequestedGoalId;
        public int AssignedSlot;
        public int EffectiveGoalId;
        public int GoalRank;
        public int ConsumingAgentCount;
        public uint ConsumedWorldVersion;
    }

    internal struct CrowdConsumptionFactRow
    {
        public long StepId;
        public int Frame;
        public int ActiveGoalCount;
        public int GroundAgentCount;
        public int SurfaceAgentCount;
        public int AirAgentCount;
        public int AirQueriesExecuted;
        public int AirConfinementEscapes;
        public int PendingDestructionChunks;
        public CrowdSurfaceAvoidanceTier ExecutedSurfaceTier;
        public CrowdSurfaceAvoidanceTier NextSurfaceTier;
        public uint WorldVersion;
        public int GoalRankStartOffset;
        public int GoalRankCount;
        public int GoalConsumptionStartOffset;
        public int GoalConsumptionCount;
    }

    internal struct CrowdInjectionState
    {
        public CrowdTraceSite Site;
        public long TargetStepId;
        public int PayloadBytes;
        public byte Armed;
        public int FiredCount;
        public long SpanId;
        public uint FlowId;
        public int ScheduleFrame;
        public int ExecutedFrame;
        public int ExecutedThreadId;
        public long BeginTick;
        public long EndTick;
    }

    internal static class CrowdMeasurementMarkers
    {
        public static readonly IntPtr InjectionProbeMarker = CreateSpanMarker("Crowd.InjectionProbe");
        public static readonly IntPtr DelayedControlProbeMarker = CreateSpanMarker("Crowd.DelayedControlProbe");
        public static readonly IntPtr FinalDrainControlProbeMarker = CreateSpanMarker("Crowd.FinalDrainControlProbe");
        public static readonly IntPtr StepOuterMarker = CreateSpanMarker("Crowd.StepOuter");
        public static readonly IntPtr StepSharedMarker = CreateSpanMarker("Crowd.StepShared");
        public static readonly IntPtr StepDestructionMarker = CreateSpanMarker("Crowd.StepDestruction");
        public static readonly IntPtr StepGroundMarker = CreateSpanMarker("Crowd.StepGround");
        public static readonly IntPtr StepSurfaceMarker = CreateSpanMarker("Crowd.StepSurface");
        public static readonly IntPtr StepAirMarker = CreateSpanMarker("Crowd.StepAir");
        public static readonly IntPtr StepSyncMarker = CreateSpanMarker("Crowd.StepSync");
        public static readonly IntPtr TransformSyncMarker = CreateSpanMarker("Crowd.TransformSync");
        public static readonly IntPtr PostDrainCollectMarker = CreateSpanMarker("Crowd.PostDrainCollect");
        public static readonly IntPtr WarmupMarker = CreateSpanMarker("Crowd.Warmup");
        public static readonly IntPtr DestructionApplyMarker = CreateSpanMarker("Crowd.DestructionApply");
        public static readonly IntPtr CalibrationSentinelMarker = CreateSpanMarker("Crowd.CalibrationSentinel");
        public static readonly IntPtr SingleAllocProbeMarker = CreateSpanMarker("Crowd.SingleAllocProbe");
        public static readonly IntPtr BackgroundProbeMarker = CreateSpanMarker("Crowd.BackgroundProbe");
        public static readonly IntPtr SessionBeginMarker = CreateSpanMarker("Crowd.SessionBegin");
        public static readonly IntPtr SessionEndMarker = CreateSpanMarker("Crowd.SessionEnd");
        public static readonly IntPtr GroundFieldUpdateMarker = CreateSpanMarker("Crowd.Ground.FieldUpdate");
        public static readonly IntPtr SurfaceRayCollectMarker = CreateSpanMarker("Crowd.Surface.RayCollect");
        public static readonly IntPtr SurfaceFieldUpdateMarker = CreateSpanMarker("Crowd.Surface.FieldUpdate");
        public static readonly IntPtr AirQueryQueueMarker = CreateSpanMarker("Crowd.Air.QueryQueue");
        public static readonly IntPtr MeasurementRecordMarker = CreateSpanMarker("Crowd.MeasurementRecord");

        private static IntPtr CreateSpanMarker(string name)
        {
            var handle = ProfilerUnsafeUtility.CreateMarker(name, ProfilerCategory.Scripts, MarkerFlags.Default, 1);
            if (handle != IntPtr.Zero)
            {
                ProfilerUnsafeUtility.SetMarkerMetadata(
                    handle,
                    0,
                    "SpanId",
                    (byte)ProfilerMarkerDataType.Int64,
                    (byte)ProfilerMarkerDataUnit.Count
                );
            }

            return handle;
        }

        public static unsafe void BeginWithSpanId(IntPtr marker, long spanId)
        {
            if (marker == IntPtr.Zero)
            {
                return;
            }

            var value = spanId;
            var meta = new ProfilerMarkerData
            {
                Type = (byte)ProfilerMarkerDataType.Int64,
                Size = sizeof(long),
                Ptr = &value,
            };
            ProfilerUnsafeUtility.BeginSampleWithMetadata(marker, 1, &meta);
        }

        public static void End(IntPtr marker)
        {
            if (marker != IntPtr.Zero)
            {
                ProfilerUnsafeUtility.EndSample(marker);
            }
        }

        public static void EmitFlow(uint flowId, ProfilerFlowEventType flowType)
        {
            if (flowId != 0u)
            {
                ProfilerUnsafeUtility.FlowEvent(flowId, flowType);
            }
        }
    }

    internal static class CrowdDelayedControlGate
    {
        private static int _released;
        private static int _currentUnityFrame;

        public static void Reset(int scheduleUnityFrame)
        {
            Volatile.Write(ref _currentUnityFrame, scheduleUnityFrame);
            Volatile.Write(ref _released, 0);
        }

        public static void Release(int releaseUnityFrame)
        {
            Volatile.Write(ref _currentUnityFrame, releaseUnityFrame);
            Volatile.Write(ref _released, 1);
        }

        public static int WaitUntilReleasedOrTimeout(int maxWaitMs)
        {
            var deadline = Stopwatch.GetTimestamp() + (Stopwatch.Frequency * maxWaitMs) / 1000L;
            while (Volatile.Read(ref _released) == 0 && Stopwatch.GetTimestamp() < deadline)
            {
                Thread.Sleep(1);
            }

            return Volatile.Read(ref _currentUnityFrame);
        }
    }

    // Burst disabled intentionally: executes a controlled 1-shot managed allocation inside the real Job dependency chain.
    internal struct CrowdAllocationProbeJob : IJob
    {
        public int PayloadBytes;
        public long SpanId;
        public uint FlowId;
        public int SlotIndex;
        public byte IsDelayedControl;
        public byte WaitForDelayedGate;

        [Unity.Collections.LowLevel.Unsafe.NativeDisableContainerSafetyRestriction]
        public NativeArray<CrowdInjectionState> States;

        public void Execute()
        {
            var execFrame = 0;
            if (WaitForDelayedGate != 0)
            {
                execFrame = CrowdDelayedControlGate.WaitUntilReleasedOrTimeout(500);
            }

            var marker =
                IsDelayedControl != 0
                    ? CrowdMeasurementMarkers.DelayedControlProbeMarker
                    : CrowdMeasurementMarkers.InjectionProbeMarker;
            var t0 = Stopwatch.GetTimestamp();
            CrowdMeasurementMarkers.BeginWithSpanId(marker, SpanId);
            if (FlowId != 0u)
            {
                CrowdMeasurementMarkers.EmitFlow(FlowId, ProfilerFlowEventType.Next);
            }

            var payload = new byte[PayloadBytes];
            payload[0] = 1;
            if (PayloadBytes > 1)
            {
                payload[PayloadBytes - 1] = (byte)(SpanId & 0xFF);
            }

            GC.KeepAlive(payload);
            CrowdMeasurementMarkers.End(marker);
            var t1 = Stopwatch.GetTimestamp();

            var st = States[SlotIndex];
            var tid = Thread.CurrentThread.ManagedThreadId;
            st.FiredCount += 1;
            st.ExecutedThreadId = tid;
            if (execFrame > 0)
            {
                st.ExecutedFrame = execFrame;
            }

            st.BeginTick = t0;
            st.EndTick = t1;
            States[SlotIndex] = st;
        }
    }

    // Clock/worker calibration control job ONLY (never labeled with Ground/Surface/Air).
    internal struct CrowdTimedCalibrationJob : IJob
    {
        public int SpinTicks;
        public int SlotIndex;
        public NativeArray<long> OutBeginTicks;
        public NativeArray<long> OutEndTicks;
        public NativeArray<int> OutThreadIds;

        public void Execute()
        {
            var t0 = Stopwatch.GetTimestamp();
            var target = t0 + SpinTicks;
            while (Stopwatch.GetTimestamp() < target)
            {
                Thread.SpinWait(16);
            }

            var t1 = Stopwatch.GetTimestamp();
            OutBeginTicks[SlotIndex] = t0;
            OutEndTicks[SlotIndex] = t1;
            OutThreadIds[SlotIndex] = Thread.CurrentThread.ManagedThreadId;
        }
    }

    internal sealed class CrowdMeasurementSink : IDisposable
    {
        public const int MaxInjectionSlots = 24;

        private readonly CrowdMeasurementSpanRow[] _spans;
        private readonly CrowdResourceFactRow[] _resourceFacts;
        private readonly CrowdSyncFactRow[] _syncFacts;
        private readonly CrowdSyncBindingRow[] _syncBindings;
        private readonly CrowdConsumptionFactRow[] _consumptionFacts;
        private readonly CrowdGoalRankRow[] _goalRanks;
        private readonly CrowdGoalConsumptionRow[] _goalConsumptions;
        private NativeArray<CrowdInjectionState> _injections;
        private NativeArray<CrowdInjectionState> _delayedControlStates;
        private readonly int _mainThreadId;
        private int _spanCount;
        private int _resourceFactCount;
        private int _syncFactCount;
        private int _syncBindingCount;
        private int _consumptionFactCount;
        private int _goalRankCount;
        private int _goalConsumptionCount;
        private int _injectionCount;
        private long _nextSpanId = 1L;
        private int _nextFlowId = 1000;
        private bool _overflowed;
        private bool _disposed;

        public int SpanCount => _spanCount;
        public int ResourceFactCount => _resourceFactCount;
        public int SyncFactCount => _syncFactCount;
        public int SyncBindingCount => _syncBindingCount;
        public int ConsumptionFactCount => _consumptionFactCount;
        public int GoalRankCount => _goalRankCount;
        public int GoalConsumptionCount => _goalConsumptionCount;
        public int InjectionCount => _injectionCount;
        public bool Overflowed => _overflowed;
        public long Frequency => Stopwatch.Frequency;
        public int MainThreadId => _mainThreadId;

        public CrowdMeasurementSink(
            int maxSpans = 16384,
            int maxSteps = 2048,
            int maxSyncBindings = 524288,
            int maxGoalConsumptions = 32768
        )
        {
            _spans = new CrowdMeasurementSpanRow[Math.Max(64, maxSpans)];
            _resourceFacts = new CrowdResourceFactRow[Math.Max(64, maxSteps)];
            _syncFacts = new CrowdSyncFactRow[Math.Max(64, maxSteps * 4)];
            _syncBindings = new CrowdSyncBindingRow[Math.Max(256, maxSyncBindings)];
            _consumptionFacts = new CrowdConsumptionFactRow[Math.Max(64, maxSteps)];
            _goalRanks = new CrowdGoalRankRow[Math.Max(256, maxSteps * 16)];
            _goalConsumptions = new CrowdGoalConsumptionRow[Math.Max(256, maxGoalConsumptions)];
            _injections = new NativeArray<CrowdInjectionState>(MaxInjectionSlots, Allocator.Persistent);
            _delayedControlStates = new NativeArray<CrowdInjectionState>(1, Allocator.Persistent);
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
        }

        public void Reset()
        {
            _spanCount = 0;
            _resourceFactCount = 0;
            _syncFactCount = 0;
            _syncBindingCount = 0;
            _consumptionFactCount = 0;
            _goalRankCount = 0;
            _goalConsumptionCount = 0;
            _injectionCount = 0;
            _overflowed = false;
            for (var i = 0; i < _injections.Length; i++)
            {
                _injections[i] = default;
            }

            _delayedControlStates[0] = default;
        }

        public long NextSpanId() => Interlocked.Increment(ref _nextSpanId);

        public uint NextFlowId() => (uint)Interlocked.Increment(ref _nextFlowId);

        public int ArmInjection(CrowdTraceSite site, int payloadBytes, long targetStepId = 0L)
        {
            if (_injectionCount >= _injections.Length)
            {
                _overflowed = true;
                return -1;
            }

            var slot = _injectionCount++;
            _injections[slot] = new CrowdInjectionState
            {
                Site = site,
                TargetStepId = targetStepId,
                PayloadBytes = payloadBytes,
                Armed = 1,
                FiredCount = 0,
                SpanId = NextSpanId(),
                FlowId = NextFlowId(),
                ScheduleFrame = -1,
                ExecutedFrame = -1,
                ExecutedThreadId = 0,
                BeginTick = 0L,
                EndTick = 0L,
            };
            return slot;
        }

        public CrowdInjectionState GetInjectionState(int slot) => _injections[slot];

        public ReadOnlySpan<CrowdMeasurementSpanRow> GetRecordedSpans() => new(_spans, 0, _spanCount);

        public ReadOnlySpan<CrowdResourceFactRow> GetRecordedResourceFacts() =>
            new(_resourceFacts, 0, _resourceFactCount);

        public ReadOnlySpan<CrowdSyncFactRow> GetRecordedSyncFacts() => new(_syncFacts, 0, _syncFactCount);

        public ReadOnlySpan<CrowdSyncBindingRow> GetRecordedSyncBindings() => new(_syncBindings, 0, _syncBindingCount);

        public ReadOnlySpan<CrowdConsumptionFactRow> GetRecordedConsumptionFacts() =>
            new(_consumptionFacts, 0, _consumptionFactCount);

        public ReadOnlySpan<CrowdGoalRankRow> GetRecordedGoalRanks() => new(_goalRanks, 0, _goalRankCount);

        public ReadOnlySpan<CrowdGoalConsumptionRow> GetRecordedGoalConsumptions() =>
            new(_goalConsumptions, 0, _goalConsumptionCount);

        public void RecordResourceFact(in CrowdResourceFactRow row)
        {
            if (_resourceFactCount >= _resourceFacts.Length)
            {
                _overflowed = true;
                return;
            }

            _resourceFacts[_resourceFactCount++] = row;
        }

        public int BeginSyncBindings() => _syncBindingCount;

        public void RecordSyncBinding(long agentId, int localIndex, int actualTransformId)
        {
            if (_syncBindingCount >= _syncBindings.Length)
            {
                _overflowed = true;
                return;
            }

            _syncBindings[_syncBindingCount++] = new CrowdSyncBindingRow
            {
                AgentId = agentId,
                LocalIndex = localIndex,
                ActualTransformId = actualTransformId,
            };
        }

        public void RecordSyncFact(in CrowdSyncFactRow row)
        {
            if (_syncFactCount >= _syncFacts.Length)
            {
                _overflowed = true;
                return;
            }

            _syncFacts[_syncFactCount++] = row;
        }

        public int BeginGoalRanks() => _goalRankCount;

        public void RecordGoalRank(long stepId, int rank, int goalId, byte priority)
        {
            if (_goalRankCount >= _goalRanks.Length)
            {
                _overflowed = true;
                return;
            }

            _goalRanks[_goalRankCount++] = new CrowdGoalRankRow
            {
                StepId = stepId,
                Rank = rank,
                GoalId = goalId,
                Priority = priority,
            };
        }

        public int BeginGoalConsumptions() => _goalConsumptionCount;

        public void RecordGoalConsumption(in CrowdGoalConsumptionRow row)
        {
            if (_goalConsumptionCount >= _goalConsumptions.Length)
            {
                _overflowed = true;
                return;
            }

            _goalConsumptions[_goalConsumptionCount++] = row;
        }

        public void RecordConsumptionFact(in CrowdConsumptionFactRow row)
        {
            if (_consumptionFactCount >= _consumptionFacts.Length)
            {
                _overflowed = true;
                return;
            }

            _consumptionFacts[_consumptionFactCount++] = row;
        }

        public void RecordSpan(
            int worldId,
            long stepId,
            int frame,
            long spanId,
            CrowdTraceCategory category,
            CrowdTraceSite site,
            long beginTick,
            long endTick,
            int count = 0
        )
        {
            if (_spanCount >= _spans.Length)
            {
                _overflowed = true;
                return;
            }

            _spans[_spanCount++] = new CrowdMeasurementSpanRow
            {
                WorldId = worldId,
                StepId = stepId,
                Frame = frame,
                SpanId = spanId,
                Category = category,
                Site = site,
                BeginTick = beginTick,
                EndTick = endTick,
                Hz = Stopwatch.Frequency,
                ThreadId = Thread.CurrentThread.ManagedThreadId,
                Count = count,
            };
        }

        public void TryExecuteMainInjection(CrowdTraceSite site, long stepId, int frame)
        {
            for (var i = 0; i < _injectionCount; i++)
            {
                var st = _injections[i];
                if (st.Armed == 0 || st.Site != site)
                {
                    continue;
                }

                if (st.TargetStepId != 0L && st.TargetStepId != stepId)
                {
                    continue;
                }

                st.Armed = 0;
                st.ScheduleFrame = frame;
                st.ExecutedFrame = frame;
                var marker =
                    site == CrowdTraceSite.FinalDrainControl
                        ? CrowdMeasurementMarkers.FinalDrainControlProbeMarker
                        : CrowdMeasurementMarkers.InjectionProbeMarker;
                var t0 = Stopwatch.GetTimestamp();
                CrowdMeasurementMarkers.BeginWithSpanId(marker, st.SpanId);
                CrowdMeasurementMarkers.EmitFlow(st.FlowId, ProfilerFlowEventType.Begin);
                var payload = new byte[st.PayloadBytes];
                payload[0] = 1;
                if (st.PayloadBytes > 1)
                {
                    payload[st.PayloadBytes - 1] = (byte)(st.SpanId & 0xFF);
                }

                GC.KeepAlive(payload);
                CrowdMeasurementMarkers.EmitFlow(st.FlowId, ProfilerFlowEventType.End);
                CrowdMeasurementMarkers.End(marker);
                var t1 = Stopwatch.GetTimestamp();

                st.FiredCount += 1;
                st.ExecutedThreadId = Thread.CurrentThread.ManagedThreadId;
                st.BeginTick = t0;
                st.EndTick = t1;
                _injections[i] = st;
            }
        }

        public unsafe JobHandle TryScheduleWorkerInjection(
            CrowdTraceSite site,
            long stepId,
            int frame,
            JobHandle dependency
        )
        {
            var current = dependency;
            var ptr = (CrowdInjectionState*)
                Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(
                    _injections
                );
            for (var i = 0; i < _injectionCount; i++)
            {
                var st = ptr[i];
                if (st.Armed == 0 || st.Site != site)
                {
                    continue;
                }

                if (st.TargetStepId != 0L && st.TargetStepId != stepId)
                {
                    continue;
                }

                st.Armed = 0;
                st.ScheduleFrame = frame;
                st.ExecutedFrame = frame;
                ptr[i] = st;

                CrowdMeasurementMarkers.EmitFlow(st.FlowId, ProfilerFlowEventType.Begin);
                var job = new CrowdAllocationProbeJob
                {
                    PayloadBytes = st.PayloadBytes,
                    SpanId = st.SpanId,
                    FlowId = st.FlowId,
                    SlotIndex = i,
                    IsDelayedControl = (byte)(site == CrowdTraceSite.DelayedControl ? 1 : 0),
                    WaitForDelayedGate = 0,
                    States = _injections,
                };
                current = job.Schedule(current);
                JobHandle.ScheduleBatchedJobs();
                break;
            }

            return current;
        }

        public CrowdInjectionState GetDelayedControlState() => _delayedControlStates[0];

        public JobHandle ScheduleDelayedControlProbe(int payloadBytes, int scheduleFrame, out int slot, out uint flowId)
        {
            slot = 0;
            var spanId = NextSpanId();
            flowId = NextFlowId();
            CrowdDelayedControlGate.Reset(scheduleFrame);
            var st = new CrowdInjectionState
            {
                Site = CrowdTraceSite.DelayedControl,
                PayloadBytes = payloadBytes,
                SpanId = spanId,
                FlowId = flowId,
                TargetStepId = 0L,
                Armed = 0,
                ScheduleFrame = scheduleFrame,
                ExecutedFrame = -1,
            };
            _delayedControlStates[0] = st;

            CrowdMeasurementMarkers.EmitFlow(flowId, ProfilerFlowEventType.Begin);
            var job = new CrowdAllocationProbeJob
            {
                PayloadBytes = st.PayloadBytes,
                SpanId = st.SpanId,
                FlowId = flowId,
                SlotIndex = 0,
                IsDelayedControl = 1,
                WaitForDelayedGate = 1,
                States = _delayedControlStates,
            };
            var handle = job.Schedule();
            JobHandle.ScheduleBatchedJobs();
            return handle;
        }

        public void ReleaseDelayedControlGate(int currentUnityFrame)
        {
            CrowdDelayedControlGate.Release(currentUnityFrame);
        }

        public void CompleteDelayedControlProbe(JobHandle handle, uint flowId)
        {
            handle.Complete();
            CrowdMeasurementMarkers.EmitFlow(flowId, ProfilerFlowEventType.End);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_injections.IsCreated)
            {
                _injections.Dispose();
            }

            if (_delayedControlStates.IsCreated)
            {
                _delayedControlStates.Dispose();
            }
        }
    }
}
